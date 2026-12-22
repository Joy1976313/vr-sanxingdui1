using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

// ESP32-C5 + BMI270 串口头部追踪（单目眼镜屏桌面模式）。
// 固件协议: "IMU,seq,t_us,sensor_ticks,ax,ay,az,gx,gy,gz,status" 115200 8N1，加速度 m/s^2，角速度 rad/s。
// 姿态解算移植自 D:\vr_imu\Codes\read_imu.py（静止3秒标定零偏 + 加速度修正互补滤波，body→world 四元数）。
// 使用方式：直接按 Play。F6 归中，F7 重新标定，F8 显隐面板，F12 暂停/恢复追踪。
[DefaultExecutionOrder(-100)]
public sealed class ImuHeadTracking : MonoBehaviour
{
    [Header("串口（AUTO = 自动扫描 COM1~64 识别固件数据流）")]
    public string portName = "AUTO";

    List<string> lastDenied = new List<string>();   // 已警告过的被占用串口（避免每秒刷屏）

    [Header("板子贴在眼镜上的安装轴（必须互相垂直；2026-12 按实机症状标定）")]
    public Vector3Int forwardAxis = new Vector3Int(0, -1, 0); // 朝前轴：传感器 -Y 从面部朝前
    public Vector3Int upAxis = new Vector3Int(0, 0, 1);       // 朝上轴：传感器 +Z 指向头顶

    [Header("界面")]
    public bool showOverlay = true;

    const double G = 9.80665;

    // ---------- 串口 P/Invoke（Unity 用户程序集没有 System.IO.Ports） ----------
    const uint GENERIC_READ = 0x80000000u;
    const uint OPEN_EXISTING = 3u;
    static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
    const uint PURGE_RXABORT = 0x2, PURGE_RXCLEAR = 0x8;

    [StructLayout(LayoutKind.Sequential)]
    struct DCB
    {
        public uint DCBlength, BaudRate, Flags;
        public ushort wReserved, XonLim, XoffLim;
        public byte ByteSize, Parity, StopBits;
        public byte XonChar, XoffChar, ErrorChar, EofChar, EvtChar;
        public ushort wReserved1;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct COMMTIMEOUTS
    {
        public uint ReadIntervalTimeout, ReadTotalTimeoutMultiplier, ReadTotalTimeoutConstant,
                    WriteTotalTimeoutMultiplier, WriteTotalTimeoutConstant;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr sec, uint creation, uint flags, IntPtr tmpl);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetCommState(IntPtr h, ref DCB dcb);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetCommState(IntPtr h, ref DCB dcb);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetCommTimeouts(IntPtr h, ref COMMTIMEOUTS t);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ReadFile(IntPtr h, byte[] buf, uint toRead, out uint read, IntPtr overlapped);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool PurgeComm(IntPtr h, uint flags);

    // Flags 位 0 = fBinary；DTR/RTS 控制位（4-5、12-13）保持 0 = DISABLE，
    // 与 read_imu.py 的 dtr=False/rts=False 一致，避免打开串口触发板子复位。
    const uint DCB_BINARY = 0x1;

    // ---------- 四元数（w,x,y,z，右手系、+Z 朝上，与 read_imu.py 完全一致） ----------
    struct DQuat { public double w, x, y, z; }

    static DQuat Mul(DQuat a, DQuat b) => new DQuat
    {
        w = a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z,
        x = a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
        y = a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x,
        z = a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w,
    };

    static DQuat Conj(DQuat a) => new DQuat { w = a.w, x = -a.x, y = -a.y, z = -a.z };

    static DQuat AxisAngle(double theta, double ux, double uy, double uz)
    {
        double len = Math.Sqrt(ux * ux + uy * uy + uz * uz);
        if (len < 1e-12) { ux = 1; uy = uz = 0; len = 1; }
        double s = Math.Sin(theta / 2) / len;
        return new DQuat { w = Math.Cos(theta / 2), x = ux * s, y = uy * s, z = uz * s };
    }

    static void Rotate(DQuat q, ref double vx, ref double vy, ref double vz)
    {
        double tx = 2 * (q.y * vz - q.z * vy);
        double ty = 2 * (q.z * vx - q.x * vz);
        double tz = 2 * (q.x * vy - q.y * vx);
        vx += q.w * tx + (q.y * tz - q.z * ty);
        vy += q.w * ty + (q.z * tx - q.x * tz);
        vz += q.w * tz + (q.x * ty - q.y * tx);
    }

    // 姿态融合：静止窗口标定陀螺零偏，运行时用加速度方向修正漂移（k=1.5）。
    sealed class Fusion
    {
        DQuat q;
        bool hasQ;
        double lastT = double.NaN;
        readonly double[] bias = new double[3];
        readonly List<double[]> window = new List<double[]>(600);

        public bool Calibrated { get; private set; }
        public double CalibrationProgress
        {
            get
            {
                if (window.Count == 0 || window[^1][0] <= window[0][0]) return 0;
                return Math.Min(1, (window[^1][0] - window[0][0]) / 2.8);
            }
        }

        public void Reset()
        {
            Calibrated = false;
            hasQ = false;
            lastT = double.NaN;
            bias[0] = bias[1] = bias[2] = 0;
            window.Clear();
        }

        public DQuat Update(double ax, double ay, double az, double gx, double gy, double gz, double tSec)
        {
            double norm = Math.Sqrt(ax * ax + ay * ay + az * az);
            bool tRegressed = !double.IsNaN(lastT) && tSec <= lastT;
            double dt = double.IsNaN(lastT) ? 0 : tSec - lastT;
            lastT = tSec;
            if (tRegressed) { hasQ = false; window.Clear(); }

            if (!Calibrated)
            {
                double maxW = Math.Max(Math.Abs(gx), Math.Max(Math.Abs(gy), Math.Abs(gz)));
                if (Math.Abs(norm - G) < 0.12 * G && maxW < 0.12) window.Add(new[] { tSec, gx, gy, gz });
                else window.Clear();
                if (window.Count > 400 && window[^1][0] - window[0][0] >= 2.8)
                {
                    double maxStd = 0;
                    for (int c = 1; c <= 3; c++)
                    {
                        double sum = 0;
                        for (int i = 0; i < window.Count; i++) sum += window[i][c];
                        double mean = sum / window.Count, varSum = 0;
                        for (int i = 0; i < window.Count; i++) { double d = window[i][c] - mean; varSum += d * d; }
                        maxStd = Math.Max(maxStd, Math.Sqrt(varSum / window.Count));
                    }
                    if (maxStd < 0.008)
                    {
                        for (int c = 1; c <= 3; c++)
                        {
                            double sum = 0;
                            for (int i = 0; i < window.Count; i++) sum += window[i][c];
                            bias[c - 1] = sum / window.Count;
                        }
                        Calibrated = true;
                        hasQ = false;
                        window.Clear();
                    }
                }
            }

            if (!hasQ && norm > 1e-6)
            {
                double roll = Math.Atan2(ay, az);
                double pitch = Math.Atan2(-ax, Math.Sqrt(ay * ay + az * az));
                q = Mul(AxisAngle(pitch, 0, 1, 0), AxisAngle(roll, 1, 0, 0));
                hasQ = true;
            }
            if (!hasQ) { q = new DQuat { w = 1 }; hasQ = true; }

            if (dt > 0 && dt < 0.1)
            {
                double ox = gx - bias[0], oy = gy - bias[1], oz = gz - bias[2];
                if (Math.Abs(norm - G) < 0.15 * G)
                {
                    double mx = ax / norm, my = ay / norm, mz = az / norm;
                    double px = 2 * (q.x * q.z - q.w * q.y);
                    double py = 2 * (q.w * q.x + q.y * q.z);
                    double pz = 1 - 2 * (q.x * q.x + q.y * q.y);
                    ox += 1.5 * (my * pz - mz * py);
                    oy += 1.5 * (mz * px - mx * pz);
                    oz += 1.5 * (mx * py - my * px);
                }
                double speed = Math.Sqrt(ox * ox + oy * oy + oz * oz);
                q = Mul(q, AxisAngle(speed * dt, ox, oy, oz));
                double n = Math.Sqrt(q.w * q.w + q.x * q.x + q.y * q.y + q.z * q.z);
                q.w /= n; q.x /= n; q.y /= n; q.z /= n;
            }
            return q;
        }
    }

    // ---------- 线程发布的快照 ----------
    struct Snapshot
    {
        public bool connected, calibrated, hasQ;
        public DQuat q;
        public double progress, hz, lastDataMono;
        public int samples;
        public string port;
    }

    readonly object gate = new object();
    Snapshot snap;
    volatile bool resetRequested;
    volatile bool running;
    Thread reader;
    AutoResetEvent retry = new AutoResetEvent(false);

    // 解算器跨组件共享：转场重建组件后无需重新静止标定（零偏只与板子有关）
    static readonly Fusion SharedFusion = new Fusion();

    // ---------- 主线程状态 ----------
    Camera cam;
    Quaternion refRot0 = Quaternion.identity; // 游戏正前方基准（首次稳定时记录，F6 不改它）
    bool refRot0Valid;
    DQuat q0;
    bool recentered, warnedBusy, axisWarned;
    bool trackingEnabled = true;
    bool axesValid = true;
    Behaviour[] poseDrivers;

    static double MonoNow() => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

    void OnEnable()
    {
        running = true;
        reader = new Thread(ThreadLoop) { IsBackground = true, Name = "ImuHeadTracking.Serial" };
        reader.Start();
        Application.onBeforeRender += ApplyPose;
    }

    void OnDisable()
    {
        Application.onBeforeRender -= ApplyPose;
        running = false;
        retry.Set();
        if (reader != null) reader.Join(800);
        reader = null;
        if (cam != null) EnsurePoseDrivers(true); // 归还相机控制权
        cam = null;
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.f6Key.wasPressedThisFrame) Recenter(true);
            if (kb.f7Key.wasPressedThisFrame)
            {
                resetRequested = true;
                recentered = false;
                Debug.Log("[IMU头部追踪] 已请求重新标定：请把板子静止放好约 3 秒");
            }
            if (kb.f8Key.wasPressedThisFrame && DebugMode.Enabled) showOverlay = !showOverlay;
            if (kb.f12Key.wasPressedThisFrame)
            {
                trackingEnabled = !trackingEnabled;
                Debug.Log("[IMU头部追踪] " + (trackingEnabled ? "恢复追踪" : "暂停追踪（鼠标视角交还模拟器）"));
            }
        }
    }

    void LateUpdate() => ApplyPose();

    // ---------- 相机接管 ----------
    void ApplyPose()
    {
        if (cam == null || !cam)
        {
            cam = null;
            var origin = FindFirstObjectByType<XROrigin>();
            cam = origin != null && origin.Camera != null ? origin.Camera : Camera.main;
            poseDrivers = null;
            if (cam != null)
            {
                recentered = false;   // 新相机（转场/重挂载）需要重新归中
                refRot0Valid = false; // 正前方基准也要按新相机的初始朝向重记
            }
        }
        if (cam == null) return;

        if (!axesValid) { EnsurePoseDrivers(true); return; }
        if (XRSettings.isDeviceActive)
        {
            EnsurePoseDrivers(true);
            return; // 真实 XR 设备接入时永不接管（首次检测会记一条日志）
        }

        Snapshot s;
        lock (gate) s = snap;
        bool fresh = s.connected && MonoNow() - s.lastDataMono < 0.5;
        bool active = trackingEnabled && fresh && s.hasQ;

        EnsurePoseDrivers(!active); // 有实时数据时从模拟器手里接管相机
        if (!active) return;
        if (!recentered)
        {
            if (s.calibrated) Recenter(false);
            else return;
        }
        cam.transform.rotation = refRot0 * RelativeRotation(s.q);
    }

    // rel = q0⁻¹ ⊗ q，再按 head_scene.py 的朝前/朝上轴映射成相机旋转
    Quaternion RelativeRotation(DQuat q)
    {
        Vector3 f = ((Vector3)(Vector3Int)forwardAxis).normalized;
        Vector3 u = ((Vector3)(Vector3Int)upAxis).normalized;
        Vector3 right = Vector3.Cross(f, u);
        if (right.sqrMagnitude < 0.5f)
        {
            if (!axisWarned)
            {
                axisWarned = true;
                Debug.LogError("[IMU头部追踪] forwardAxis 与 upAxis 必须互相垂直，已暂停 IMU 视角（可在 Inspector 修改后重新 Play）");
            }
            axesValid = false;
            return Quaternion.identity;
        }

        var rel = Mul(Conj(q0), q);
        double fx = f.x, fy = f.y, fz = f.z, ux = u.x, uy = u.y, uz = u.z;
        Rotate(rel, ref fx, ref fy, ref fz);
        Rotate(rel, ref ux, ref uy, ref uz);
        Vector3 fwd = new Vector3((float)fx, (float)fy, (float)fz);
        Vector3 up = new Vector3((float)ux, (float)uy, (float)uz);
        var F = new Vector3(Vector3.Dot(fwd, right), Vector3.Dot(fwd, u), Vector3.Dot(fwd, f));
        var U = new Vector3(Vector3.Dot(up, right), Vector3.Dot(up, u), Vector3.Dot(up, f));
        return Quaternion.LookRotation(F, U);
    }

    void Recenter(bool manual)
    {
        Snapshot s;
        lock (gate) s = snap;
        if (!s.hasQ || cam == null) return;
        q0 = s.q;
        // 正前方基准只在首次稳定（自动归中）时记录；手动 F6 只把当前物理朝向
        // 对应到这个基准上，视角会立即回到游戏最初的正前方，而不是留在原地。
        if (!refRot0Valid || !manual)
        {
            refRot0 = cam.transform.rotation;
            refRot0Valid = true;
        }
        recentered = true;
        Debug.Log(manual
            ? "[IMU头部追踪] 已归中：视角回到游戏正前方（基准 = 首次稳定时的朝向）"
            : "[IMU头部追踪] 已自动归中：当前物理朝向设为游戏正前方");
    }

    // 相机上的 Tracked Pose Driver（XR 模拟器的写入者）：IMU 追踪时禁用，暂停/无数据时启用
    void EnsurePoseDrivers(bool simControls)
    {
        if (cam == null) return;
        if (poseDrivers == null)
        {
            var list = new List<Behaviour>();
            for (var t = cam.transform; t != null && t.GetComponent<XROrigin>() == null; t = t.parent)
                foreach (var b in t.GetComponents<Behaviour>())
                    if (b != null && b.GetType().Name == "TrackedPoseDriver") list.Add(b);
            poseDrivers = list.ToArray();
        }
        foreach (var b in poseDrivers)
            if (b != null && b.enabled != simControls) b.enabled = simControls;
    }

    /// <summary>当前是否正在驱动相机位姿（IMU 在线且有 0.5 秒内的新数据）。桌面键鼠模式据此避让鼠标视角。</summary>
    public bool IsDrivingPose
    {
        get
        {
            if (!trackingEnabled || cam == null) return false;
            Snapshot s;
            lock (gate) s = snap;
            return s.connected && MonoNow() - s.lastDataMono < 0.5 && s.hasQ;
        }
    }

    // ---------- 串口线程 ----------
    void ThreadLoop()
    {
        while (running)
        {
            IntPtr h = IntPtr.Zero;
            string port = null;
            try
            {
                port = OpenCandidate(out h);
                if (h == IntPtr.Zero)
                {
                    lock (gate) { snap.connected = false; snap.port = null; }
                    if (!warnedBusy)
                    {
                        warnedBusy = true;
                        Debug.LogWarning("[IMU头部追踪] 未找到可用串口：确认板子已插好；若 Python 观察台(viewer_3d.py)在运行请先关闭它");
                    }
                    retry.WaitOne(1000);
                    continue;
                }
                RunStream(h, port);
            }
            catch (Exception e) { Debug.LogWarning("[IMU头部追踪] " + e.Message); }
            finally
            {
                if (h != IntPtr.Zero) CloseHandle(h);
                lock (gate) { snap.connected = false; }
            }
            if (running) retry.WaitOne(600);
        }
    }

    // 识别失败口的冷却表：手柄扫描器会反复开我们正在识别的口（抢锁），识别失败后
    // 双方各冷却 10s 再碰这个口（两个组件固件特征不同，同一口只会属于一方）
    static readonly System.Collections.Generic.Dictionary<string, double> rejectedUntil = new();

    string OpenCandidate(out IntPtr h)
    {
        h = IntPtr.Zero;
        string explicitPort = portName?.Trim();
        if (!string.IsNullOrEmpty(explicitPort) && !string.Equals(explicitPort, "AUTO", StringComparison.OrdinalIgnoreCase))
        {
            h = TryOpen("\\\\.\\COM" + PortDigits(explicitPort), out _);
            return h != IntPtr.Zero ? explicitPort : explicitPort;
        }
        var denied = new List<string>();
        for (int i = 1; i <= 64 && running; i++)
        {
            string name = "COM" + i;
            if (rejectedUntil.TryGetValue(name, out var until) && MonoNow() < until) continue;   // 冷却期：让给手柄扫描器
            h = TryOpen("\\\\.\\COM" + i, out int lastErr);
            if (h == IntPtr.Zero)
            {
                if (lastErr == 5) denied.Add(name); // ERROR_ACCESS_DENIED = 被其他程序占用
                continue;
            }
            return name;
        }
        if (denied.Count > 0)
        {
            bool changed = denied.Count != lastDenied.Count;
            if (!changed)
                for (int i = 0; i < denied.Count && !changed; i++)
                    if (denied[i] != lastDenied[i]) changed = true;
            if (changed)
            {
                lastDenied = new List<string>(denied);
                Debug.LogWarning("[IMU头部追踪] 以下串口被其他程序占用（手柄/观察台占用属正常）：" + string.Join(", ", denied));
            }
        }
        return null;
    }

    static string PortDigits(string s)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in s) if (c >= '0' && c <= '9') sb.Append(c);
        return sb.Length > 0 ? sb.ToString() : s;
    }

    IntPtr TryOpen(string path, out int lastErr)
    {
        lastErr = 0;
        var h = CreateFileW(path, GENERIC_READ, 0, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h == INVALID_HANDLE_VALUE)
        {
            lastErr = Marshal.GetLastWin32Error();
            return IntPtr.Zero;
        }
        var dcb = new DCB { DCBlength = (uint)Marshal.SizeOf<DCB>() };
        if (!GetCommState(h, ref dcb))
        {
            CloseHandle(h);
            return IntPtr.Zero;
        }
        dcb.BaudRate = 115200;
        dcb.ByteSize = 8;
        dcb.Parity = 0;
        dcb.StopBits = 0;
        dcb.Flags = DCB_BINARY;
        if (!SetCommState(h, ref dcb))
        {
            CloseHandle(h);
            return IntPtr.Zero;
        }
        var to = new COMMTIMEOUTS { ReadIntervalTimeout = 1, ReadTotalTimeoutConstant = 50 };
        if (!SetCommTimeouts(h, ref to))
        {
            CloseHandle(h);
            return IntPtr.Zero;
        }
        PurgeComm(h, PURGE_RXABORT | PURGE_RXCLEAR);
        return h;
    }

    void RunStream(IntPtr h, string port)
    {
        var fusion = SharedFusion;
        var lineBuf = new List<byte>(256);
        var buf = new byte[4096];
        var dts = new List<double>(256);
        double lastValid = MonoNow();
        bool accepted = false, stallWarned = false;
        double acceptDeadline = MonoNow() + 1.2;
        double lastTUs = double.NaN;

        while (running)
        {
            double now = MonoNow();
            if (!accepted && now > acceptDeadline) break;
            if (accepted && now - lastValid > 15) break;
            if (resetRequested)
            {
                fusion.Reset();
                resetRequested = false;
            }
            if (!ReadFile(h, buf, (uint)buf.Length, out uint got, IntPtr.Zero))
            {
                Debug.LogWarning("[IMU头部追踪] 串口读取失败，尝试重连（板子可能被拔出）");
                break;
            }
            if (got == 0)
            {
            if (got == 0)
            {
                double now = MonoNow();
                if (!accepted && now > acceptDeadline)
                {
                    rejectedUntil[port] = MonoNow() + 10.0;        // 冷却 10s：把口让给手柄扫描器
                    break;                                          // 这个口上不是 IMU 固件 → 试下一个
                }
                if (accepted && now - lastValid > 15) break;       // 数据流断了 → 重连
                if (now - lastValid > 5 && !stallWarned)
                {
                    stallWarned = true;
                    Debug.LogWarning("[IMU头部追踪] 5 秒没有新数据（检查 USB 线/供电）");
                }
                continue;
            }
                if (now - lastValid > 5 && !stallWarned)
                {
                    stallWarned = true;
                    Debug.LogWarning("[IMU头部追踪] 5 秒没有新数据（检查 USB 线/供电）");
                }
                continue;
            }
            stallWarned = false;
            for (uint i = 0; i < got; i++)
            {
                byte b = buf[i];
                if (b == '\n')
                {
                    if (lineBuf.Count == 0) continue;
                    var text = System.Text.Encoding.ASCII.GetString(lineBuf.ToArray()).Trim('\r');
                    lineBuf.Clear();
                    if (!accepted && text.StartsWith("{", StringComparison.Ordinal) &&
                        text.Contains("\"jx\"") && text.Contains("\"trig\""))
                        return;  // 手柄固件，让 WandLink 接管此串口。
                    var s = ParseSample(text);
                    if (s == null) continue;
                    if (!accepted)
                    {
                        accepted = true;
                        warnedBusy = false;
                        Debug.Log("[IMU头部追踪] 已连接 " + port + "：BMI270 数据流正常");
                    }
                    double tSec = s.Value.tUs / 1e6;
                    if (!double.IsNaN(lastTUs) && tSec > lastTUs)
                    {
                        dts.Add(tSec - lastTUs);
                        if (dts.Count > 200) dts.RemoveAt(0);
                    }
                    lastTUs = tSec;
                    var q = fusion.Update(s.Value.ax, s.Value.ay, s.Value.az, s.Value.gx, s.Value.gy, s.Value.gz, tSec);
                    double sum = 0;
                    for (int k = 0; k < dts.Count; k++) sum += dts[k];
                    lock (gate)
                    {
                        snap.connected = true;
                        snap.calibrated = fusion.Calibrated;
                        snap.hasQ = true;
                        snap.q = q;
                        snap.progress = fusion.CalibrationProgress;
                        snap.samples++;
                        snap.hz = dts.Count > 0 ? dts.Count / sum : 0;
                        snap.lastDataMono = MonoNow();
                        snap.port = port;
                    }
                    lastValid = MonoNow();
                }
                else if (lineBuf.Count < 256) lineBuf.Add(b);
                else lineBuf.Clear(); // 异常长行，丢弃
            }
        }
    }

    struct Sample { public double tUs, ax, ay, az, gx, gy, gz; }

    static Sample? ParseSample(string line)
    {
        var parts = line.Split(',');
        if (parts.Length != 11 || parts[0] != "IMU") return null;
        try
        {
            double seq = double.Parse(parts[1], CultureInfo.InvariantCulture);
            int status = int.Parse(parts[10], CultureInfo.InvariantCulture);
            var s = new Sample
            {
                tUs = double.Parse(parts[2], CultureInfo.InvariantCulture),
                ax = double.Parse(parts[4], CultureInfo.InvariantCulture),
                ay = double.Parse(parts[5], CultureInfo.InvariantCulture),
                az = double.Parse(parts[6], CultureInfo.InvariantCulture),
                gx = double.Parse(parts[7], CultureInfo.InvariantCulture),
                gy = double.Parse(parts[8], CultureInfo.InvariantCulture),
                gz = double.Parse(parts[9], CultureInfo.InvariantCulture),
            };
            if (seq < 0 || s.tUs < 0 || status < 0 || status > 255) return null;
            return s;
        }
        catch (Exception) { return null; }
    }

    // ---------- 悬浮状态面板 ----------
    void OnGUI()
    {
        if (!showOverlay || !DebugMode.Enabled) return;   // 状态面板属于调试显示
        Snapshot s;
        lock (gate) s = snap;
        string line1, line2 = "", line3 = "F6 归中   F7 重新标定   F8 显隐面板   F12 暂停/恢复";
        if (!trackingEnabled) line1 = "IMU 头部追踪：已暂停（F12 恢复，鼠标视角交还模拟器）";
        else if (!s.connected) line1 = "IMU 头部追踪：未连接，正在扫描串口…";
        else if (!s.calibrated) line1 = $"IMU 头部追踪：{s.port} | {s.hz:F0} Hz | 标定中 {s.progress:P0}（保持板子静止）";
        else
        {
            var rel = recentered ? Mul(Conj(q0), s.q) : s.q;
            double roll = Math.Atan2(2 * (rel.w * rel.x + rel.y * rel.z), 1 - 2 * (rel.x * rel.x + rel.y * rel.y));
            double pitch = Math.Asin(Math.Max(-1, Math.Min(1, 2 * (rel.w * rel.y - rel.z * rel.x))));
            double yaw = Math.Atan2(2 * (rel.w * rel.z + rel.x * rel.y), 1 - 2 * (rel.y * rel.y + rel.z * rel.z));
            double deg = 180.0 / Math.PI;
            line1 = $"IMU 头部追踪：{s.port} | {s.hz:F0} Hz | 已标定" + (MonoNow() - s.lastDataMono > 0.5 ? " | 数据中断…" : "");
            line2 = $"偏航 {yaw * deg:+0.0;-0.0}°  俯仰 {pitch * deg:+0.0;-0.0}°  翻滚 {roll * deg:+0.0;-0.0}°" + (recentered ? "（相对正前方）" : "（等待归中）");
        }
        var box = new Rect(12, 12, 500, 72);
        GUI.Box(box, "");
        GUI.Label(new Rect(box.x + 10, box.y + 8, box.width - 20, 20), line1);
        GUI.Label(new Rect(box.x + 10, box.y + 28, box.width - 20, 20), line2);
        GUI.Label(new Rect(box.x + 10, box.y + 48, box.width - 20, 20), line3);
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
    // 必须主动转移到新相机，否则换场景后头追失效
    internal static void Attach()
    {
        if (XRSettings.isDeviceActive) return; // 真实 VR 头显接入时永不接管
        var scene = SceneManager.GetActiveScene();
        XROrigin origin = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            origin = root.GetComponentInChildren<XROrigin>(true);
            if (origin != null) break;
        }
        var target = origin != null && origin.Camera != null ? origin.Camera : Camera.main;
        if (target == null) return;
        var existing = FindFirstObjectByType<ImuHeadTracking>();
        if (existing != null)
        {
            if (existing.transform == target.transform) return;
            Destroy(existing); // 残留在旧场景相机上，主动转移
        }
        target.gameObject.AddComponent<ImuHeadTracking>();
        Debug.Log("[IMU头部追踪] 已自动挂载到相机 " + target.name + "：开始时保持板子静止约 3 秒完成标定，然后按 F6 归中");
    }
}
