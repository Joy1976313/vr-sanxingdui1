using System;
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

    [Serializable]
    struct Packet { public double gx, gy, gz, ts; public double arriveMono; }

    readonly object gate = new object();
    Packet latestRaw;
    bool hasRaw;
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

    /// <summary>世界系视线射线：起点 = 相机位置，方向 = 相机旋转 × 相机系视线方向。</summary>
    public Ray GazeRay => cam != null
        ? new Ray(cam.transform.position, cam.transform.rotation * localDir)
        : new Ray(Vector3.zero, Vector3.forward);

    /// <summary>世界系视线方向（不沿线检测）。</summary>
    public Vector3 WorldDirection => GazeRay.direction;

    void OnEnable()
    {
        Instance = this;
        running = true;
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
                lock (gate) { latestRaw = p; hasRaw = true; }
            }
            catch (SocketException) { if (running) Thread.Sleep(50); }
            catch (Exception) { /* 坏包直接丢弃 */ }
        }
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.f11Key.wasPressedThisFrame)
        {
            showMarker = !showMarker;
            Debug.Log("[眼动] 落点标记 " + (showMarker ? "显示" : "隐藏") + "（F11 切换）");
        }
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
        bool show = showMarker && HasDirection && hasDir && cam != null;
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

    void OnGUI()
    {
        if (!showMarker || cam == null || !HasDirection || !hasDir) return;
        // 视线方向在屏幕上的投影点（世界远点 → 屏幕 → GUI 坐标，兼容 Game 视图缩放）
        var worldPoint = cam.transform.position + cam.transform.rotation * localDir;
        var sp = cam.WorldToScreenPoint(worldPoint);
        if (sp.z < 0) return;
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

    // ---------- 播放时自动挂载到 XR Origin 相机 ----------
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoAttach()
    {
        Attach();
        SceneManager.sceneLoaded += (_, _) => Attach();
    }

    static void Attach()
    {
        if (FindFirstObjectByType<GazeTracker>() != null) return;
        var origin = FindFirstObjectByType<XROrigin>();
        var target = origin != null && origin.Camera != null ? origin.Camera : Camera.main;
        if (target == null) return;
        target.gameObject.AddComponent<GazeTracker>();
        Debug.Log("[眼动] GazeTracker 已挂载 " + target.name + "：等待 UDP 数据；F11 显隐落点标记");
    }
}
