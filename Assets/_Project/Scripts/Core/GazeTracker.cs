using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// 接收 Python 眼动仪（Desktop/eye_tracker，UDP JSON）的视线方向。
/// 协议：{"gx":..,"gy":..,"gz":..,"ts":..}，gx/gy/gz 为眼球模型坐标系下的单位方向向量，
/// 由 process.py 每帧发送（瞳孔丢失时停发）。
/// 提供：相机系视线方向、世界视线射线、屏幕准星 + 3D 落点标记（验证眼动准度用）。
/// 播放时自动挂到 XR Origin 相机；F11 显隐落点标记与准星。
/// 轴向映射默认 gx→+X、gy→−Y（图像 y 向下）、gz→−Z（其 z 朝后），
/// 方向不对时在 Inspector 勾选/取消对应 flip 即可。
/// </summary>
[DefaultExecutionOrder(-90)]
public sealed class GazeTracker : MonoBehaviour
{
    public static GazeTracker Instance { get; private set; }

    [Header("UDP 接收（Python 端发往 127.0.0.1）")]
    [SerializeField] private int listenPort = 9751;

    [Header("轴向映射（勾选 = 该分量取反，用落点标记校准）")]
    [SerializeField] private bool flipX;    // 默认 gx 即 Unity 右
    [SerializeField] private bool flipY = true;  // 图像 y 向下 → Unity y 向上
    [SerializeField] private bool flipZ = true;  // Python z 朝后 → Unity +Z 朝前

    [Header("表现")]
    [SerializeField, Range(0.05f, 1f), Tooltip("视线方向 EMA 平滑系数，越小越稳越迟钝")]
    private float smoothing = 0.35f;
    [SerializeField, Tooltip("超过该秒数没收到新包判定为丢失")]
    private float staleSeconds = 0.5f;
    [SerializeField] private bool showMarker = true;
    [SerializeField, Tooltip("视线没命中任何碰撞体时，落点放在沿射线的这个距离上")]
    private float fallbackDistance = 3f;
    [SerializeField, Tooltip("落点射线检测的碰撞层")]
    private LayerMask hitMask = ~0;
    [SerializeField] private float maxRayDistance = 50f;

    [Header("标定（F3 开始/取消：依次注视屏幕圆点，每人每次佩戴后建议标一次）")]
    [SerializeField, Tooltip("每个标定点的停留时长(秒)，后半段才采样")]
    private float calibPointSeconds = 2.5f;
    // 5 点标定（中 + 左、右、下、上），点位内收到 0.35~0.65：
    // 避免 VR 视野/眼镜光学边缘裁掉，也方便手持标定
    private static readonly Vector2[] CalibPoints =
    {
        new(0.50f, 0.50f), new(0.35f, 0.50f), new(0.65f, 0.50f), new(0.50f, 0.35f), new(0.50f, 0.65f),
    };
    private const int MinCalibPoints = 4; // 5 点里允许丢 1 个点仍能求解仿射
    struct CalSample { public float fx, fy, u, v; public int mode; }
    private readonly List<CalSample> calibSamples = new();      // 每个标定点取中位数后的一条样本
    private readonly List<CalSample> pointGlintSamples = new(); // 当前累积点：glint 特征原始采样
    private readonly List<CalSample> pointGeomSamples = new();  // 当前累积点：几何回退原始采样
    private float calibRms;                                      // 最近一次标定的拟合残差（视口比例）
    private bool calibrating, calibrated;
    private int calibIndex;
    private float calibClock;
    private float a0, a1, a2, b0, b1, b2; // 视线特征→屏幕落点 的仿射映射

    // 标定特征（协议 v2）：优先 glint 向量（瞳孔-glint，对手持抖动不敏感），回退几何方向
    private float fxs, fys;                // 平滑后的特征值
    private bool hasFeature;               // 是否收到过特征字段 (f==1)
    private int featureMode = -1;          // 最新包的特征来源：1=glint 0=几何
    private int calibFeatureMode = -1;     // 本次标定锁定的特征来源（拒绝混合样本）
    private int calibSkipped;              // 标定中因特征来源不一致被丢弃的样本数
    private string calibFeatureModeName => calibFeatureMode == 1 ? "glint" : calibFeatureMode == 0 ? "几何" : "未知";

    [Serializable]
    struct Packet { public double gx, gy, gz, ts; public double fx, fy; public int gm, f; public double arriveMono; }

    readonly object gate = new object();
    Packet latestRaw;
    bool hasRaw;
    long packetsTotal;      // 累计收到的合法包数（状态栏显示）
    int firstLogged;        // 首包只打一次日志
    UdpClient client;
    Thread reader;
    volatile bool running;

    Vector3 localDir = Vector3.forward;  // 相机系视线方向（平滑后）
    double lastArriveMono = double.NegativeInfinity;
    Camera cam;
    GameObject marker;

    static double MonoNow() => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

    /// <summary>眼动数据是否新鲜（新于 staleSeconds）。</summary>
    public bool HasDirection => MonoNow() - lastArriveMono < staleSeconds;

    /// <summary>相机系视线方向（平滑后，单位向量）。</summary>
    public Vector3 LocalDirection => localDir;

    /// <summary>世界系视线射线：已标定时由屏幕落点反推，未标定时用相机系方向。</summary>
    public Ray GazeRay => cam != null ? cam.ViewportPointToRay(GazeViewport) : new Ray(Vector3.zero, Vector3.forward);

    /// <summary>当前视线的屏幕落点（0~1 视口坐标）。已标定走仿射映射，未标定按方向投影。</summary>
    public Vector2 GazeViewport
    {
        get
        {
            if (!hasDir || cam == null) return new Vector2(0.5f, 0.5f);
            if (calibrated && hasFeature)
            {
                float u = a0 + a1 * fxs + a2 * fys;
                float v = b0 + b1 * fxs + b2 * fys;
                return new Vector2(Mathf.Clamp01(u), Mathf.Clamp01(v));
            }
            var sp = cam.WorldToViewportPoint(cam.transform.position + cam.transform.rotation * localDir);
            return new Vector2(Mathf.Clamp01(sp.x), Mathf.Clamp01(sp.y));
        }
    }

    /// <summary>世界系视线方向（不沿线检测）。</summary>
    public Vector3 WorldDirection => GazeRay.direction;

    void OnEnable()
    {
        Instance = this;
        running = true;
        LoadCalib();
        reader = new Thread(ReadLoop) { IsBackground = true, Name = "GazeTracker.Udp" };
        reader.Start();
    }

    void OnDisable()
    {
        Instance = null;
        running = false;
        try { client?.Close(); } catch { /* 已关闭 */ }
        if (reader != null) reader.Join(500);
        reader = null;
        if (marker != null) Destroy(marker);
        marker = null;
    }

    void ReadLoop()
    {
        try { client = new UdpClient(listenPort); }
        catch (Exception e)
        {
            Debug.LogWarning("[眼动] UDP 端口 " + listenPort + " 打不开（被占用？）：" + e.Message);
            return;
        }
        Debug.Log("[眼动] 已在 UDP " + listenPort + " 监听，等待 Python 眼动仪数据…");
        while (running)
        {
            try
            {
                IPEndPoint remote = null;
                var data = client.Receive(ref remote);
                var p = JsonUtility.FromJson<Packet>(System.Text.Encoding.ASCII.GetString(data));
                p.arriveMono = MonoNow();   // 记录真实到达时间，供丢失检测（JSON 里没有该字段）
                lock (gate) { latestRaw = p; hasRaw = true; packetsTotal++; }
                if (System.Threading.Interlocked.Exchange(ref firstLogged, 1) == 0)
                    Debug.Log("[眼动] 已收到首个 UDP 包 — 通道打通，画面右上角应有状态与准星");
            }
            catch (SocketException) { if (running) Thread.Sleep(50); }
            catch (Exception) { /* 坏包直接丢弃 */ }
        }
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null && DebugMode.Enabled && kb.f11Key.wasPressedThisFrame)
        {
            showMarker = !showMarker;
            Debug.Log("[眼动] 落点标记 " + (showMarker ? "显示" : "隐藏") + "（F11 切换）");
        }
        if (kb != null && kb.f3Key.wasPressedThisFrame) StartCalibration();
        if (calibrating) TickCalibration();
    }

    void LateUpdate()
    {
        if (cam == null || !cam)
        {
            var origin = FindFirstObjectByType<XROrigin>();
            cam = origin != null && origin.Camera != null ? origin.Camera : Camera.main;
        }
        Packet p; bool h;
        lock (gate) { p = latestRaw; h = hasRaw; }
        if (h)
        {
            lastArriveMono = p.arriveMono;
            var mapped = Map(p.gx, p.gy, p.gz);
            localDir = Vector3.Slerp(localDir, mapped, smoothing).normalized;
            hasDir = true;
            if (p.f == 1)
            {
                if (!hasFeature) { fxs = (float)p.fx; fys = (float)p.fy; }
                else { fxs = Mathf.Lerp(fxs, (float)p.fx, smoothing); fys = Mathf.Lerp(fys, (float)p.fy, smoothing); }
                hasFeature = true;
                featureMode = p.gm;
            }
        }
        UpdateMarker();
    }

    bool hasDir;

    Vector3 Map(double gx, double gy, double gz)
    {
        float x = (float)gx * (flipX ? -1f : 1f);
        float y = (float)gy * (flipY ? -1f : 1f);
        float z = (float)gz * (flipZ ? -1f : 1f);
        var v = new Vector3(x, y, z);
        return v.sqrMagnitude < 1e-6f ? Vector3.forward : v.normalized;
    }

    void UpdateMarker()
    {
        // 落点球是调试显示：正式游玩（DebugMode 关闭）不出现
        bool show = DebugMode.Enabled && showMarker && HasDirection && hasDir && cam != null && !calibrating;
        if (show && marker == null) BuildMarker();
        if (marker != null && marker.activeSelf != show) marker.SetActive(show);
        if (!show || cam == null) return;
        var ray = GazeRay;
        Vector3 land = Physics.Raycast(ray, out var hit, maxRayDistance, hitMask, QueryTriggerInteraction.Ignore)
            ? hit.point
            : ray.GetPoint(fallbackDistance);
        marker.transform.position = land;
    }

    void BuildMarker()
    {
        marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        marker.name = "GazeLandingMarker";
        Destroy(marker.GetComponent<Collider>());   // 标记不参与任何碰撞/射线
        marker.transform.localScale = new Vector3(0.06f, 0.06f, 0.06f);
        var r = marker.GetComponent<Renderer>();
        var m = new Material(Shader.Find("Sprites/Default")) { color = new Color(1f, 0.78f, 0.25f) };
        r.sharedMaterial = m;
    }

    // ---------- 9 点标定：把视线特征映射到屏幕落点，吸收个体差异与安装偏差 ----------
    // 手持眼镜时会抖：每个点只采后半段，并对该点所有采样取中位数（抗抖动尖峰/误检），
    // 再优先用 glint 特征做最小二乘仿射拟合（残差过大时判失败提示重标）。
    void StartCalibration()
    {
        if (calibrating) { calibrating = false; Debug.Log("[眼动] 标定已取消"); return; }
        if (!HasDirection) { Debug.LogWarning("[眼动] 标定需要眼动数据：先让 Python 端运行并检测到瞳孔"); return; }
        calibrating = true;
        calibIndex = 0;
        calibClock = 0f;
        calibSamples.Clear();
        pointGlintSamples.Clear();
        pointGeomSamples.Clear();
        calibFeatureMode = -1;
        calibSkipped = 0;
        calibRms = 0f;
        Debug.Log("[眼动] 开始 5 点标定：请依次注视屏幕上的圆点，尽量托稳眼镜（可把肘部靠在桌面/双手拿稳）");
    }

    void TickCalibration()
    {
        if (cam == null) return;
        calibClock += Time.deltaTime;
        var t = CalibPoints[Mathf.Clamp(calibIndex, 0, CalibPoints.Length - 1)];
        // 后半段才采样：给眼睛移到目标点的时间；glint / 几何回退分开存，优先用 glint
        if (calibClock > calibPointSeconds * 0.5f && HasDirection && hasFeature)
        {
            var s = new CalSample { fx = fxs, fy = fys, u = t.x, v = t.y };
            if (featureMode == 1) pointGlintSamples.Add(s);
            else pointGeomSamples.Add(s);
        }
        if (calibClock >= calibPointSeconds)
        {
            CollapseCalibPoint();
            calibClock = 0f;
            calibIndex++;
            if (calibIndex >= CalibPoints.Length) FinishCalibration();
        }
    }

    // 一个点结束：对 glint/几何两类采样各取中位数，优先保留 glint 那一类
    void CollapseCalibPoint()
    {
        var glint = MedianSample(pointGlintSamples, 1);
        var geom = MedianSample(pointGeomSamples, 0);
        pointGlintSamples.Clear();
        pointGeomSamples.Clear();

        // 有足够 glint 样本就收 glint 点；否则退而收几何点（Finish 时会报告来源）
        if (glint.HasValue) calibSamples.Add(glint.Value);
        else if (geom.HasValue) calibSamples.Add(geom.Value);
        else calibSkipped++;
    }

    static CalSample? MedianSample(List<CalSample> src, int mode)
    {
        if (src.Count < 4) return null; // 该点有效帧太少，视为无效点
        var fx = new List<float>(src.Count);
        var fy = new List<float>(src.Count);
        foreach (var s in src) { fx.Add(s.fx); fy.Add(s.fy); }
        fx.Sort(); fy.Sort();
        return new CalSample
        {
            fx = fx[fx.Count / 2], fy = fy[fy.Count / 2],
            u = src[0].u, v = src[0].v, mode = mode
        };
    }

    void FinishCalibration()
    {
        calibrating = false;
        if (SolveAffine(out int used, out int mode))
        {
            calibrated = true;
            calibFeatureMode = mode;
            SaveCalib();
            Debug.Log($"[眼动] 标定完成（{used} 个标定点，来源={calibFeatureModeName}，残差 RMS≈{calibRms * 100f:0.0}% 视口，已保存，下次 Play 自动生效）");
            if (used < CalibPoints.Length)
                Debug.LogWarning($"[眼动] 有 {CalibPoints.Length - used} 个标定点因抖动/丢帧被丢弃，仍用其余点完成标定；若落点偏差大请按 F3 重标");
            if (mode == 0)
                Debug.LogWarning("[眼动] 本次标定用的是几何回退特征（没检测到 glint）——手持抖动会直接进误差。建议确认红外补光正常后按 F3 重标");
        }
        else
        {
            Debug.LogWarning($"[眼动] 标定求解失败（有效标定点 {calibSamples.Count} 不足或残差过大，丢弃 {calibSkipped}）——请按 F3 重试；手持时把肘部靠桌/双手托稳眼镜");
        }
    }

    bool SolveAffine(out int used, out int mode)
    {
        // 优先用 glint 特征点（至少 MinCalibPoints 个），没有足够 glint 点再用几何点
        int nGlint = 0, nGeom = 0;
        foreach (var s in calibSamples) { if (s.mode == 1) nGlint++; else nGeom++; }
        mode = nGlint >= MinCalibPoints ? 1 : (nGeom >= MinCalibPoints ? 0 : -1);
        used = 0;
        if (mode < 0) return false;

        double[,] N = new double[3, 3];
        double[] ru = new double[3], rv = new double[3];
        foreach (var s in calibSamples)
        {
            if (s.mode != mode) continue;
            double[] row = { 1.0, s.fx, s.fy };
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++) N[i, j] += row[i] * row[j];
                ru[i] += row[i] * s.u;
                rv[i] += row[i] * s.v;
            }
            used++;
        }
        var ca = SolveLinear(N, ru);
        var cb = SolveLinear(N, rv);
        if (ca == null || cb == null) return false;
        a0 = (float)ca[0]; a1 = (float)ca[1]; a2 = (float)ca[2];
        b0 = (float)cb[0]; b1 = (float)cb[1]; b2 = (float)cb[2];

        // 拟合残差（视口比例）：太大说明采样期间抖动/误检严重，判失败让用户重标
        double err = 0; int cnt = 0;
        foreach (var s in calibSamples)
        {
            if (s.mode != mode) continue;
            double pu = a0 + a1 * s.fx + a2 * s.fy;
            double pv = b0 + b1 * s.fx + b2 * s.fy;
            err += (pu - s.u) * (pu - s.u) + (pv - s.v) * (pv - s.v);
            cnt++;
        }
        calibRms = cnt > 0 ? (float)Math.Sqrt(err / cnt) : 0f;
        if (calibRms > 0.20f) return false; // 平均偏差 >20% 屏幕，认为标定不可信
        return true;
    }

    static double[] SolveLinear(double[,] A, double[] b)
    {
        int n = A.GetLength(0);
        var M = (double[,])A.Clone();
        var y = (double[])b.Clone();
        for (int col = 0; col < n; col++)
        {
            int piv = col;
            for (int r = col + 1; r < n; r++)
                if (Math.Abs(M[r, col]) > Math.Abs(M[piv, col])) piv = r;
            if (Math.Abs(M[piv, col]) < 1e-9) return null;
            for (int j = 0; j < n; j++) (M[col, j], M[piv, j]) = (M[piv, j], M[col, j]);
            (y[col], y[piv]) = (y[piv], y[col]);
            for (int r = col + 1; r < n; r++)
            {
                double f = M[r, col] / M[col, col];
                for (int j = col; j < n; j++) M[r, j] -= f * M[col, j];
                y[r] -= f * y[col];
            }
        }
        var x = new double[n];
        for (int r = n - 1; r >= 0; r--)
        {
            double s = y[r];
            for (int j = r + 1; j < n; j++) s -= M[r, j] * x[j];
            x[r] = s / M[r, r];
        }
        return x;
    }

    void SaveCalib()
    {
        PlayerPrefs.SetInt("GazeCalibrated", 1);
        PlayerPrefs.SetFloat("GazeCal.a0", a0); PlayerPrefs.SetFloat("GazeCal.a1", a1); PlayerPrefs.SetFloat("GazeCal.a2", a2);
        PlayerPrefs.SetFloat("GazeCal.b0", b0); PlayerPrefs.SetFloat("GazeCal.b1", b1); PlayerPrefs.SetFloat("GazeCal.b2", b2);
        PlayerPrefs.Save();
    }

    void LoadCalib()
    {
        if (PlayerPrefs.GetInt("GazeCalibrated", 0) != 1) return;
        a0 = PlayerPrefs.GetFloat("GazeCal.a0"); a1 = PlayerPrefs.GetFloat("GazeCal.a1"); a2 = PlayerPrefs.GetFloat("GazeCal.a2");
        b0 = PlayerPrefs.GetFloat("GazeCal.b0"); b1 = PlayerPrefs.GetFloat("GazeCal.b1"); b2 = PlayerPrefs.GetFloat("GazeCal.b2");
        calibrated = true;
        Debug.Log("[眼动] 已加载历史标定结果（重新佩戴/换人后建议按 F3 重新标定）");
    }

    void OnGUI()
    {
        if (!showMarker) return;
        if (!DebugMode.Enabled)
        {
            // 正式游玩只保留标定 UI（给佩戴者标定属于设备配置，不算调试信息）
            if (calibrating) DrawCalibrationUI();
            return;
        }
        DrawStatus();
        if (calibrating) { DrawCalibrationUI(); return; }
        if (cam == null || !HasDirection || !hasDir) return;
        var sp = cam.ViewportToScreenPoint(new Vector3(GazeViewport.x, GazeViewport.y, 5f));
        var gui = GUIUtility.ScreenToGUIPoint(new Vector2(sp.x, Screen.height - sp.y));
        var old = GUI.color;
        GUI.color = new Color(1f, 0.78f, 0.25f, 0.95f);
        GUI.DrawTexture(new Rect(gui.x - 10f, gui.y - 1f, 7f, 2f), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(gui.x + 3f, gui.y - 1f, 7f, 2f), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(gui.x - 1f, gui.y - 10f, 2f, 7f), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(gui.x - 1f, gui.y + 3f, 2f, 7f), Texture2D.whiteTexture);
        GUI.Label(new Rect(gui.x + 16f, gui.y + 8f, 220f, 20f), "视线落点");
        GUI.color = old;
    }

    // 右上角常驻状态条：没数据时也显示，用于区分"Python 没发"和"瞳孔没检测到"
    void DrawStatus()
    {
        long n;
        lock (gate) n = packetsTotal;
        string msg;
        var c = Color.white;
        if (n == 0)
        {
            msg = "眼动: 未收到数据 — 请确认 Python 眼动程序已启动（UDP→9751）且其窗口中检测到瞳孔";
            c = new Color(1f, 0.45f, 0.3f);
        }
        else if (!HasDirection)
        {
            msg = $"眼动: 数据中断（{MonoNow() - lastArriveMono:F0} 秒前停发，共 {n} 包）— 检查摄像头是否还能检测到瞳孔";
            c = new Color(1f, 0.62f, 0.2f);
        }
        else
        {
            string mode = featureMode == 1 ? "glint" : featureMode == 0 ? "几何" : "?";
            msg = $"眼动: 在线 共{n}包 特征:{mode} {(calibrated ? "已标定" : "未标定·按F3标定")}  |  F11 显隐";
            c = calibrated ? new Color(0.4f, 1f, 0.55f) : new Color(1f, 0.9f, 0.4f);
        }
        var r = new Rect(Screen.width - 570f, 12f, 558f, 38f);
        GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = c;
        GUI.Label(new Rect(r.x + 8f, r.y + 4f, r.width - 16f, 30f), msg);
        GUI.color = Color.white;
    }

    // 标定模式全屏 UI：暗幕 + 当前目标点 + 进度
    void DrawCalibrationUI()
    {
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
        var vp = CalibPoints[Mathf.Clamp(calibIndex, 0, CalibPoints.Length - 1)];
        Vector2 gui;
        if (cam != null)
        {
            var sp = cam.ViewportToScreenPoint(new Vector3(vp.x, vp.y, 5f));
            gui = GUIUtility.ScreenToGUIPoint(new Vector2(sp.x, Screen.height - sp.y));
        }
        else
        {
            gui = new Vector2(Screen.width / 2f, Screen.height / 2f);
        }
        GUI.color = new Color(1f, 0.78f, 0.25f);
        GUI.DrawTexture(new Rect(gui.x - 16f, gui.y - 16f, 32f, 32f), Texture2D.whiteTexture);
        GUI.color = Color.black;
        GUI.DrawTexture(new Rect(gui.x - 9f, gui.y - 9f, 18f, 18f), Texture2D.whiteTexture);
        GUI.color = Color.white;
        GUI.Label(new Rect(20f, 20f, 760f, 30f),
            $"注视圆点 {calibIndex + 1}/{CalibPoints.Length}   剩余 {Mathf.Max(0f, calibPointSeconds - calibClock):F1} 秒   样本 {calibSamples.Count}   （保持眼镜稳定，F3 取消）");
    }

    // ---------- 播放时自动挂载到 XR Origin 相机 ----------
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoAttach()
    {
        Attach();
        SceneManager.sceneLoaded += (_, _) => Attach();
        SceneManager.activeSceneChanged += (_, _) => Attach();
    }

    // 挂到"当前活动场景"的相机；场景切换回调触发时旧场景实例还活着，
    // 必须主动转移到新相机，否则换场景后眼动接收失效
    internal static void Attach()
    {
        var scene = SceneManager.GetActiveScene();
        XROrigin origin = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            origin = root.GetComponentInChildren<XROrigin>(true);
            if (origin != null) break;
        }
        var target = origin != null && origin.Camera != null ? origin.Camera : Camera.main;
        if (target == null) return;
        var existing = FindFirstObjectByType<GazeTracker>();
        if (existing != null)
        {
            if (existing.transform == target.transform) return;
            Destroy(existing); // 残留在旧场景相机上，主动转移
        }
        target.gameObject.AddComponent<GazeTracker>();
        Debug.Log("[眼动] GazeTracker 已挂载 " + target.name + "：等待 UDP 数据；F11 显隐落点标记");
    }
}
