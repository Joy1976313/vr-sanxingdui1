using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 自制手柄（ESP32-C3 SuperMini + BMI270 + 双轴摇杆 + 2×轻触 + 微动扳机）的 USB 串口链路。
/// 固件：Tools/Wand/WandFirmware（USB 数据线 115200，50Hz 一行 JSON）。
/// 本组件自动扫描 COM1~64 识别手柄数据流（与 IMU 头部追踪器可共存，各占一个串口）。
///
/// 手柄是否在用由数据自动识别：0.5 秒内有包即"已连接"，断流或没插手柄时
/// 自动退回键鼠，完全不影响无硬件调试（因此不需要专门的切换快捷键）。
///
/// 映射（移动/跳跃在桌面键鼠模式 F4 内生效；E/F 等效对 CampaignTool 在任何模式都生效）：
///   摇杆     = 移动（模拟量，轻推慢走、推满=冲刺）  ※摇杆按压开关因硬件故障故意不使用
///   微动扳机 = E 等效（抓取/佩戴面具/推门/确认）
///   侧键1    = F 等效（金杖光束/使用）
///   侧键2    = 跳跃；长按 0.8 秒 = 指向归中（对准当前视线方向）
///   BMI270   = 手柄指向——桌面模式 E 的射线、普通模式金杖光束都跟随这个方向（"枝头指向"）
/// </summary>
[DefaultExecutionOrder(-10001)]
public sealed class WandLink : MonoBehaviour
{
    [Header("指向（BMI270 装配朝向不同就改这里，配合指向归中使用）")]
    [Tooltip("握把“指向”在 BMI270 传感器坐标系里的轴；固件俯仰/横滚反了就换轴或取负")]
    public Vector3 AimAxis = Vector3.forward;

    public static bool Connected;        // 0.5 秒内有数据
    public static bool AimValid;         // BMI270 标定完成，指向可用
    public static Vector2 MoveInput;     // 摇杆 -1..1（固件已做死区）
    public static bool Sprint;           // 摇杆推满 = 冲刺
    public static bool EHeld;            // 扳机按住（CampaignTool 拾取 + 桌面抓取）
    public static bool EPressed;         // 扳机按下沿（一帧）
    public static bool FHeld;            // 侧键1按住（金杖光束/使用）
    public static bool JumpPressed;      // 侧键2按下沿（一帧）
    public static Vector3 AimDirection = Vector3.forward;
    public static Vector3 LastAccelG = Vector3.zero;   // 最近一包的原始加速度（g，传感器系）——指向标定采样用

    [Serializable]
    public class Packet
    {
        public float jx, jy;
        public int trig, b1, b2, cal;
        public float ax, ay, az;
        public float qw, qx, qy, qz;
    }

    static WandLink instance;
    readonly object gate = new object();
    Packet latest;
    bool hasLatest;
    bool pendingTriggerPress;
    int lastArriveTick = int.MinValue;

    // ---------- 串口 P/Invoke（与 ImuHeadTracking 同款：DTR/RTS 保持禁用，避免打开串口复位板子） ----------
    const uint GENERIC_READ = 0x80000000u;
    const uint OPEN_EXISTING = 3u;
    static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
    const uint PURGE_RXABORT = 0x2, PURGE_RXCLEAR = 0x8;

    [StructLayout(LayoutKind.Sequential)]
    struct DCB
    {
        public uint DCBlength, BaudRate, Flags;
        public ushort wReserved, XonLim, XoffLim;
        public byte ByteSize, Parity, StopBits, XonChar, XoffChar, ErrorChar, EofChar, EvtChar;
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

    const uint DCB_BINARY = 0x1;   // Flags 位 0 = fBinary；DTR/RTS 控制位保持 0 = 禁用

    Thread thread;
    readonly ManualResetEvent stopReader = new ManualResetEvent(false);
    internal static volatile string HandsetPort;
#if UNITY_EDITOR
    void OnPlayState(UnityEditor.PlayModeStateChange state)
    {
        if(state==UnityEditor.PlayModeStateChange.ExitingPlayMode)StopReader();
    }
#endif
    void StopReader()
    {
        running=false;
        stopReader.Set();
        if(thread==null)return;
        if(!thread.Join(1200)){
            Debug.LogWarning("[手柄] 等待旧串口线程退出，暂不重复打开");
            return;
        }
        thread=null;
        Debug.Log("[手柄] 串口线程已退出，端口已释放");
    }
    volatile bool running;
    bool loggedConnect;

    Packet prev;                          // 上一帧按键状态（算按下沿）
    float b2HeldTime;
    bool recenteredThisHold;
    Quaternion recenterOffset = Quaternion.identity;

    // —— 指向标定（Ctrl+Shift+F7 两步：杖尖朝上/朝下的加速度差分）——
    // 只标定"杖长轴在传感器系的单位向量 v_S"：静止读数 = ±g·v_S + 零偏，上下翻转差分同时消掉零偏；
    // 绕长轴滚转不改变加速度读数（细棍滚转难控制的问题被绕开）；安装角任意，v_S 不必靠近任何传感器轴。
    // v_S 是"安装常量"，存 PlayerPrefs 跨会话有效；对准偏移 O 把 v_S 的世界方向对到相机前方，随固件 yaw 基准每次开机重算。
    // 使用：AimDirection = O · q · v_S —— 绕 v_S 的滚转在指向投影中自动消失。 ——
    public static Vector3 WandShaftAxis = Vector3.forward;   // v_S：杖长轴（尖端方向）在传感器系
    public static bool WandShaftValid;                       // 已完成上下差分标定
    static int wandCalibStage;                               // 0=未标定 1=尖端朝上 2=等翻转按键 3=尖端朝下
    static Vector3 accUpSum;
    static Vector3 accDownSum;
    static float settleT;                                    // 按键后的摆姿缓冲（不计入采样）
    static float accSampleT;                                 // 静止样本累计时长
    Quaternion aimQuat = Quaternion.identity;
    bool aimHas;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        lastGoodPort = PlayerPrefs.GetString("WandLink.lastPort", "");
        if (lastGoodPort == "") lastGoodPort = null;
        WandShaftValid = PlayerPrefs.GetInt("WandShaft.valid", 0) == 1;
        if (WandShaftValid)
        {
            WandShaftAxis = new Vector3(PlayerPrefs.GetFloat("WandShaft.x"),
                PlayerPrefs.GetFloat("WandShaft.y"), PlayerPrefs.GetFloat("WandShaft.z")).normalized;
        }
        if (instance) return;
        var go = new GameObject("WandLink");
        DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideAndDontSave;
        go.AddComponent<WandLink>();
    }

    void OnEnable()
    {
        if (instance && instance != this)
        {
            enabled = false;
            return;
        }

        instance = this;
        lastGoodPort=PlayerPrefs.GetString("WandLink.lastPort","");
        loggedConnect=false;
        prev=null;
        aimHas=false;
        b2HeldTime=0;
        recenteredThisHold=false;
#if UNITY_EDITOR
        UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += StopReader;
        UnityEditor.EditorApplication.playModeStateChanged += OnPlayState;
#endif
#if UNITY_EDITOR
        orientationEnabled = UnityEditor.EditorPrefs.GetBool(OrientationPreference, true);
#endif
        if(thread!=null && thread.IsAlive)return;
        stopReader.Reset();
        running = true;
        thread = new Thread(ThreadLoop) { IsBackground = true, Name="WandLink.Serial" };
        thread.Start();
        Debug.Log("[手柄] 串口链路启动：自动扫描 COM1~64 识别手柄固件（USB 数据线，0.5s 断流自动回键鼠）");
    }

    void OnDisable()
    {
        if (!ReferenceEquals(instance,this)) return;
#if UNITY_EDITOR
        UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= StopReader;
        UnityEditor.EditorApplication.playModeStateChanged -= OnPlayState;
#endif
        StopReader();
        instance=null;
        Connected = AimValid = false;
        ClearStatics();
    }

    static void ClearStatics()
    {
        MoveInput = Vector2.zero;
        EHeld = EPressed = FHeld = JumpPressed = false;
        AimDirection = Vector3.forward;
    }

    // ---------- 串口线程：扫描 → 识别 → 持续读取 ----------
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
                    stopReader.WaitOne(450);
                    continue;
                }
                HandsetPort=port;
                if (TryStream(h, port))
                {
                    // 正常退出 = 断流/拔出 → 清状态回键鼠，稍后重扫
                    if (running) Debug.Log("[手柄] " + port + " 数据断流，重新扫描串口");
                }
            }
            catch (ThreadAbortException) { throw; }
            catch (Exception e) { if(running)Debug.LogWarning("[手柄] " + e.Message); }
            finally
            {
                if (h != IntPtr.Zero) CloseHandle(h);
                HandsetPort=null;
                lock (gate)
                {
                    hasLatest = false;
                    pendingTriggerPress = false;
                }
            }
            if (running) stopReader.WaitOne(250);
        }
    }

    // 扫描 COM1~64：串口被 IMU 头追/其他程序占用时会打开失败(error 5)，直接跳过
    static string lastGoodPort;   // 上次成功的手柄串口（PlayerPrefs 持久化，重开 Play 时免全段扫描）
    static volatile string pendingSavePort;   // 串口线程记账，主线程落盘
    static double lastScanDiag;
    static bool noPortLogged;    // "未发现串口"只提示一次；扫到可开端口时复位
    // 识别失败口的冷却表：头追扫描器会反复开我们正在识别的口（抢锁），识别失败后
    // 双方各冷却 10s 再碰这个口，错开使用权（两个组件找的固件特征不同，同一口只会属于一方）
    static readonly System.Collections.Generic.Dictionary<string, double> rejectedUntil = new();

    string OpenCandidate(out IntPtr h)
    {
        h = IntPtr.Zero;
        // 上次成功的口优先试（重烧/重插后 COM 号不变，首连从全段扫描缩到 1.2s 识别窗口）
        if (!string.IsNullOrEmpty(lastGoodPort))
        {
            h = TryOpen("\\\\.\\" + lastGoodPort, out _);
            if (h != IntPtr.Zero) return lastGoodPort;
            lastGoodPort = null;   // 上次的口已失效（换口/拔出/被占用），回退全段扫描
        }
        int busy = 0, firstBusy = 0;
        for (int i = 1; i <= 64 && running; i++)
        {
            string portName = "COM" + i;
            if (rejectedUntil.TryGetValue(portName, out var until) && MonoNow() < until) continue;   // 冷却期：让给对方扫描器
            h = TryOpen("\\\\.\\COM" + i, out int err);
            if (h != IntPtr.Zero) { noPortLogged = false; return "COM" + i; }
            if (err == 5) { busy++; if (firstBusy == 0) firstBusy = i; }
        }
        if (running)
        {
            if (busy > 0)
            {
                if (MonoNow() - lastScanDiag > 10.0)
                {
                    lastScanDiag = MonoNow();
                    Debug.LogWarning($"[手柄] 扫描 COM1-64：{busy} 个口被占用(错误5，首个 COM{firstBusy})；最常见的占用者是 Arduino IDE 的串口监视器/其他串口工具没关——关掉后自动连上");
                }
            }
            else if (!noPortLogged)
            {
                noPortLogged = true;   // 手柄未插入是常态（演示/分机调试），只提示一次不刷屏
                Debug.Log("[手柄] 扫描 COM1-64：未发现串口——手柄未插入，插入后自动接管（本提示不再重复）");
            }
        }
        return null;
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
        if (!GetCommState(h, ref dcb)) { CloseHandle(h); return IntPtr.Zero; }
        dcb.BaudRate = 115200;
        dcb.ByteSize = 8;
        dcb.Parity = 0;
        dcb.StopBits = 0;
        dcb.Flags = DCB_BINARY;
        if (!SetCommState(h, ref dcb)) { CloseHandle(h); return IntPtr.Zero; }
        var to = new COMMTIMEOUTS { ReadIntervalTimeout = 1, ReadTotalTimeoutConstant = 50 };
        if (!SetCommTimeouts(h, ref to)) { CloseHandle(h); return IntPtr.Zero; }
        PurgeComm(h, PURGE_RXABORT | PURGE_RXCLEAR);
        return h;
    }

    // 打开一个串口后：1.2 秒内识别到手柄 JSON 就长期读取；识别失败/断流则返回换下一个口
    bool TryStream(IntPtr h, string port)
    {
        var lineBuf = new List<byte>(256);
        var buf = new byte[4096];
        bool accepted = false;
        double lastValid = MonoNow();
        // 识别窗 3.0s：覆盖手柄被占用方打开时复位后的 2.5s 启动期（JSON 在复位后 2.5s 才出现）
        double acceptDeadline = MonoNow() + 3.0;
        long bytesSeen = 0;

        while (running)
        {
            if (!ReadFile(h, buf, (uint)buf.Length, out uint got, IntPtr.Zero))
            {
                Debug.LogWarning("[手柄] " + port + " 串口读取失败，重新扫描（板子可能被拔出）");
                return false;
            }
            double now = MonoNow();
            bytesSeen += got;
            if (got == 0)
            {
                if (!accepted && now > acceptDeadline)
                {
                    if (running)
                    {
                        Debug.Log($"[手柄] {port} 识别失败：3.0s 窗口内收到 {bytesSeen} 字节" +
                            (bytesSeen == 0 ? "（无数据流——占用方未发包或板子刚复位）" : "（有数据但不是手柄 JSON，通常是别的设备/固件）"));
                        rejectedUntil[port] = MonoNow() + 10.0;   // 冷却 10s：把口让给头追扫描器，避免互相抢锁
                    }
                    return false;   // 这个口上不是手柄固件 → 试下一个
                }
                if (accepted && now - lastValid > 2.0) return true;    // 数据流断了 → 重连
                continue;
            }
            for (int i = 0; i < got; i++)
            {
                byte b = buf[i];
                if (b == '\n')
                {
                    var line = Encoding.UTF8.GetString(lineBuf.ToArray()).Trim('\r');
                    lineBuf.Clear();
                    if (line.Length == 0) continue;
                    if (!accepted)
                    {
                        if (line.StartsWith("{") && line.Contains("\"jx\""))
                        {
                            accepted = true;
                            lastValid = now;
                            lastGoodPort = port;
                            pendingSavePort = port;   // 主线程统一落盘（PlayerPrefs 不能在串口线程调）
                            Debug.Log("[手柄] 已在 " + port + " 识别到手柄数据流，接管输入（断流自动回键鼠）");
                        }
                        continue;
                    }
                    ParseLine(line);
                    lastValid = now;
                }
                else if (b != '\r')
                {
                    lineBuf.Add(b);
                    if (lineBuf.Count > 400) lineBuf.Clear();   // 异常保护
                }
            }
        }
        return false;
    }

    void ParseLine(string line)
    {
        Packet p;
        try { p = JsonUtility.FromJson<Packet>(line); } catch { return; }
        if (p == null) return;
        lock (gate)
        {
            if (p.trig != 0 && (!hasLatest || latest.trig == 0))
                pendingTriggerPress = true;
            latest = p;
            hasLatest = true;
            lastArriveTick = Environment.TickCount;
        }
    }

    static double MonoNow() => (Environment.TickCount & 0x7FFFFFFF) / 1000.0;

    void Update()
    {
        if(!running && thread!=null && !thread.IsAlive && Application.isPlaying && isActiveAndEnabled){
#if UNITY_EDITOR
            if(!UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode)return;
#endif
            stopReader.Reset();
            running=true;
            thread=new Thread(ThreadLoop){IsBackground=true,Name="WandLink.Serial"};
            thread.Start();
        }
        if (pendingSavePort != null)
        {
            PlayerPrefs.SetString("WandLink.lastPort", pendingSavePort);
            PlayerPrefs.Save();
            pendingSavePort = null;
        }

        if (orientationEnabled) WandAimUpdate();

        Packet p;
        bool has;
        int arrive;
        bool triggerPressed;
        lock (gate)
        {
            p = latest;
            has = hasLatest;
            arrive = lastArriveTick;
            triggerPressed = pendingTriggerPress;
            pendingTriggerPress = false;
        }

        Connected = has && Environment.TickCount - arrive < 500;
        if (Connected && !loggedConnect)
        {
            loggedConnect = true;
            Debug.Log("[手柄] 已识别手柄输入——摇杆/扳机/侧键开始接管（拔掉或断流 0.5s 自动回键鼠）");
        }
        if (!Connected)
        {
            if (loggedConnect)
            {
                loggedConnect = false;
                Debug.Log("[手柄] 数据断流，退回键鼠控制");
            }
            ClearStatics();
            return;
        }

        // 模拟量移动（Unity 端再补一层小死区防抖）
        // 固件摇杆轴实测：jx = 前/后（+前），jy = 右/左（+右）；
        // Unity MoveInput 约定：x = 右(+)，y = 前(+)，所以这里交换两轴
        var mv = new Vector2(p.jy, p.jx);
        MoveInput = mv.magnitude < 0.08f ? Vector2.zero : mv;
        Sprint = mv.magnitude > 0.95f;

        bool trig = p.trig != 0;
        EHeld = trig;
        EPressed = triggerPressed;
        FHeld = p.b1 != 0;
        JumpPressed = p.b2 != 0 && (prev == null || prev.b2 == 0);

        // 侧键2 长按 0.8s = 指向归中（对准当前视线）
        if (orientationEnabled && p.b2 != 0)
        {
            b2HeldTime += Time.unscaledDeltaTime;
            if (b2HeldTime >= 0.8f && !recenteredThisHold)
            {
                recenteredThisHold = true;
                RecenterAim();
            }
        }
        else
        {
            b2HeldTime = 0f;
            recenteredThisHold = false;
        }

        AimValid = orientationEnabled && p.cal != 0;
        if (AimValid)
        {
            // Unity 的 Quaternion 构造函数顺序是 (x, y, z, w)，固件 JSON 是 qw/qx/qy/qz
            aimQuat = new Quaternion(p.qx, p.qy, p.qz, p.qw);
            LastAccelG = new Vector3(p.ax, p.ay, p.az);
            aimHas = true;
            var axis = WandShaftValid ? WandShaftAxis : AimAxis.normalized;
            AimDirection = (recenterOffset * aimQuat * axis).normalized;
        }

        prev = p;
    }

#if UNITY_EDITOR
    static string OrientationPreference => "Sanxingdui.WandOrientation." + Application.dataPath;
    static bool orientationEnabled;

    [UnityEditor.MenuItem("三星堆/手柄朝向传感器")]
    static void ToggleOrientation()
    {
        orientationEnabled = !UnityEditor.EditorPrefs.GetBool(OrientationPreference, true);
        UnityEditor.EditorPrefs.SetBool(OrientationPreference, orientationEnabled);
    }

    [UnityEditor.MenuItem("三星堆/手柄朝向传感器", true)]
    static bool ValidateOrientationMenu()
    {
        UnityEditor.Menu.SetChecked("三星堆/手柄朝向传感器", UnityEditor.EditorPrefs.GetBool(OrientationPreference, true));
        return true;
    }
#else
    const bool orientationEnabled = true;
#endif

    void WandAimUpdate()
    {
        // —— 手柄指向快捷键（与头显 IMU 的 F6/F7 区分：Ctrl 组合）——
        var kb = Keyboard.current;
        if (kb == null || !Connected) return;
        bool ctrl = kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
        if (ctrl && kb.f6Key.wasPressedThisFrame && AimValid)
            RecenterAim();                                  // Ctrl+F6 指向归中（键盘版侧键2长按）
        if (ctrl && kb.f7Key.wasPressedThisFrame)
            WandAimCalibrate(kb.shiftKey.isPressed);        // Ctrl+F7 对准前方 / Ctrl+Shift+F7 重标杖轴

        // 指向标定采样：按键后先留 0.8s 摆姿（不计入），再累计 1.0s 静止样本——
        // 只有 |加速度|≈1g 的样本才计入（剔除翻转动作与中间姿态的污染）
        if ((wandCalibStage == 1 || wandCalibStage == 3) && aimHas && AimValid)
        {
            settleT += Time.unscaledDeltaTime;
            if (settleT > 0.8f)
            {
                float am = LastAccelG.magnitude;
                if (am > 0.8f && am < 1.2f)
                {
                    if (wandCalibStage == 1) accUpSum += LastAccelG;
                    else accDownSum += LastAccelG;
                    accSampleT += Time.unscaledDeltaTime;
                }
                if (accSampleT >= 1.0f)
                {
                    if (wandCalibStage == 1)
                    {
                        wandCalibStage = 2;
                        StartCoroutine(CampaignReturn.Show("尖端朝上已采集——现在把手柄倒过来（杖尖朝下），再按一次 Ctrl+Shift+F7", 5f));
                        Debug.Log($"[手柄] 尖端朝上采样完成：和=({accUpSum.x:F2},{accUpSum.y:F2},{accUpSum.z:F2}) g·s");
                    }
                    else FinishWandAimCalib();
                }
            }
        }
    }

    void FinishWandAimCalib()
    {
        wandCalibStage = 0;
        var diff = accUpSum - accDownSum;
        if (diff.sqrMagnitude < 1e-4f)
        {
            Debug.LogWarning("[手柄] 上下差分为零——两次采样姿势相同，或固件过旧没有加速度数据。标定失败，请重按 Ctrl+Shift+F7");
            StartCoroutine(CampaignReturn.Show("标定失败：上下差分为零——确认做了'尖端朝上→朝下'两个动作；固件过旧请重新烧录", 4f));
            return;
        }
        WandShaftAxis = diff.normalized;                   // v_S：杖长轴（尖端方向）在传感器系
        // 符号保险：标定结束时手柄是尖端朝下，杖轴的世界方向应指向下；反了就翻转
        if (aimHas && Vector3.Dot(aimQuat * WandShaftAxis, Vector3.up) > 0f)
            WandShaftAxis = -WandShaftAxis;
        WandShaftValid = true;
        PlayerPrefs.SetFloat("WandShaft.x", WandShaftAxis.x);
        PlayerPrefs.SetFloat("WandShaft.y", WandShaftAxis.y);
        PlayerPrefs.SetFloat("WandShaft.z", WandShaftAxis.z);
        PlayerPrefs.SetInt("WandShaft.valid", 1);
        PlayerPrefs.Save();
        var cam = Camera.main;
        if (cam != null) AlignWandToCamera(cam);
        StartCoroutine(CampaignReturn.Show("杖轴标定完成并保存（上下差分法，滚转无关）", 3f));
        Debug.Log($"[手柄] 杖轴标定完成（上下差分法，传感器系）=({WandShaftAxis.x:F3},{WandShaftAxis.y:F3},{WandShaftAxis.z:F3})");
    }

    // 日常对准：杖轴当前世界方向 → 相机前方的最小旋转。
    // O 吸收固件 yaw 基准与持杖偏航；之后的偏航=绕世界竖直轴的水平扫动（小幅倾斜误差可接受），
    // 航向漂移/持杖偏航变化用侧键2长按或 Ctrl+F6 随时归中。
    void AlignWandToCamera(Camera cam)
    {
        recenterOffset = Quaternion.FromToRotation(aimQuat * WandShaftAxis, cam.transform.forward);
    }

    // 指向标定入口：fullRecalib=false 且杖系已标定 → 一键对准前方（日常，每次开机一次）；
    // fullRecalib=true 或未标定 → 三步重标：竖举解杖轴 → 按键 → 前指+顶朝上解顶面（仅传感器重新安装后需要）
    void WandAimCalibrate(bool fullRecalib)
    {
        if (!AimValid)
        {
            Debug.LogWarning("[手柄] 指向标定需要 BMI270 标定完成（开机保持握稳 3 秒）");
            return;
        }
        var cam = Camera.main;
        if (cam == null) return;

        if (!fullRecalib && WandShaftValid && wandCalibStage == 0)
        {
            AlignWandToCamera(cam);
            StartCoroutine(CampaignReturn.Show("指向已对准正前方（日常归中用侧键2长按或 Ctrl+F6）", 3f));
            Debug.Log("[手柄] 指向已对准相机前方（杖坐标系沿用上次标定）");
            return;
        }

        if (wandCalibStage == 0)
        {
            // 开始：杖尖朝上采样（先 0.8s 摆姿缓冲，再累计 1.0s 静止样本）
            accUpSum = Vector3.zero;
            accDownSum = Vector3.zero;
            settleT = 0f;
            accSampleT = 0f;
            wandCalibStage = 1;
            StartCoroutine(CampaignReturn.Show("指向标定 1/2：手柄竖直举起，杖尖朝上保持不动（约 2 秒）", 4f));
            Debug.Log("[手柄] 指向标定开始：杖尖朝上采样加速度…");
        }
        else if (wandCalibStage == 1)
        {
            // 尖端朝上采样中（缓冲+累计自动完成），此时按键无操作
        }
        else if (wandCalibStage == 2)
        {
            // 翻转确认：杖尖朝下采样
            accDownSum = Vector3.zero;
            settleT = 0f;
            accSampleT = 0f;
            wandCalibStage = 3;
            StartCoroutine(CampaignReturn.Show("指向标定 2/2：手柄倒置，杖尖朝下保持不动（约 2 秒）", 4f));
            Debug.Log("[手柄] 指向标定：杖尖朝下采样加速度…");
        }
        else if (wandCalibStage == 3)
        {
            // 尖端朝下采样中（自动完成），此时按键无操作
        }
    }

    void RecenterAim()
    {
        var cam = Camera.main;
        if (cam == null || !aimHas) return;
        var axis = WandShaftValid ? WandShaftAxis : AimAxis.normalized;
        // FromToRotation：把"杖轴当前的世界方向"最小旋转到视线方向（O 同时吸收固件 yaw 基准）
        recenterOffset = Quaternion.FromToRotation(aimQuat * axis, cam.transform.forward);
        Debug.Log("[手柄] 指向已归中（对准当前视线方向）");
    }

    // 调试模式左下角状态条：手柄链路是否正常，一眼可查
    void OnGUI()
    {
        if (!DebugMode.Enabled) return;
        var r = new Rect(12f, Screen.height - 30f, 820f, 24f);
        GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = Connected ? new Color(0.4f, 1f, 0.55f) : new Color(0.7f, 0.7f, 0.7f);
        GUI.Label(new Rect(r.x + 8f, r.y + 2f, r.width - 16f, 20f),
            Connected
                ? (AimValid
                    ? $"手柄: 已连接 · 指向有效·杖轴{(WandShaftValid ? "已标定" : "未标定(Ctrl+F7)")}  Aim=({AimDirection.x:+0.00;-0.00},{AimDirection.y:+0.00;-0.00},{AimDirection.z:+0.00;-0.00})（摇杆移动 扳机=抓取 侧键1=金杖 侧键2=跳跃/长按归中）"
                    : orientationEnabled
                        ? "手柄: 已连接 · BMI270 标定中（开机保持握稳 3 秒）"
                        : "手柄: 已连接 · 朝向传感器已关闭 · 使用相机视线瞄准")
                : "手柄: 未连接（USB 串口自动扫描中，插入固件后自动接管，键鼠不受影响）");
        GUI.color = Color.white;
    }
}
