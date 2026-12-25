using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 自制手柄（ESP32-C3 SuperMini + BMI270 + 双轴摇杆 + 2×轻触 + 微动开关）的 USB 串口链路。
/// 固件：Tools/Wand/WandFirmware（USB 数据线 115200，50Hz 一行 JSON）。
/// 本组件自动扫描 COM1~64 识别手柄数据流（与 IMU 头部追踪器可共存，各占一个串口）。
///
/// 手柄是否在用由数据自动识别：0.5 秒内有包即"已连接"，断流或没插手柄时
/// 自动退回键鼠，完全不影响无硬件调试（因此不需要专门的切换快捷键）。
///
/// 映射（移动/跳跃在桌面键鼠模式 F4 内生效；E/F 等效对 CampaignTool 在任何模式都生效）：
///   摇杆     = 移动（模拟量，轻推慢走、推满=冲刺）  ※摇杆按压开关因硬件故障故意不使用
///   侧键1    = 道具交互、推门、金杖使用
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
    public static bool EHeld;            // 按钮一按住（CampaignTool 拾取 + 桌面抓取）
    public static bool EPressed;         // 按钮一按下沿（一帧）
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
    bool pendingActionPress;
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
        centered=aimHas=false;
        b2HeldTime=0;
        recenteredThisHold=false;
#if UNITY_EDITOR
        UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += StopReader;
        UnityEditor.EditorApplication.playModeStateChanged += OnPlayState;
#endif
        rightMap=ReadMap("Wand.right");upMap=ReadMap("Wand.up");
        wristMapped=PlayerPrefs.GetInt("Wand.wrist",0)==1;
        invertWristPitch=PlayerPrefs.GetInt("Wand.manualPitchFlipV2",0)==1;
        if(wristMapped)Debug.Log($"[手柄] 四向校准已加载，上下反转={invertWristPitch}");
        stepIndex=-1;
        horizontal=PlayerPrefs.GetFloat("Wand.trimX",0);
        vertical=PlayerPrefs.GetFloat("Wand.trimY",0);
        gain=PlayerPrefs.GetFloat("Wand.gain",1);
        smoothing=PlayerPrefs.GetFloat("Wand.smooth",.022f);
        wandCalibStage=0;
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
                    pendingActionPress = false;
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
            if (p.b1 != 0 && (!hasLatest || latest.b1 == 0))
                pendingActionPress = true;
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

        var keys=Keyboard.current;
        if(keys!=null){
            Tune(keys);
            if(keys.kKey.wasPressedThisFrame ||
               (keys.ctrlKey.isPressed && keys.shiftKey.isPressed && keys.f6Key.wasPressedThisFrame))
                ToggleWrist();
        }

        Packet p;
        bool has;
        int arrive;
        bool actionPressed;
        lock (gate)
        {
            p = latest;
            has = hasLatest;
            arrive = lastArriveTick;
            actionPressed = pendingActionPress;
            pendingActionPress = false;
        }

        Connected = has && Environment.TickCount - arrive < 500;
        if (Connected && !loggedConnect)
        {
            loggedConnect = true;
            Debug.Log("[手柄] 已识别手柄输入——摇杆/侧键开始接管（拔掉或断流 0.5s 自动回键鼠）");
        }
        if (!Connected)
        {
            if (loggedConnect)
            {
                loggedConnect = false;
                Debug.Log("[手柄] 数据断流，退回键鼠控制");
            }
            stepIndex=-1; centered=aimHas=false; wandCalibStage=0;
            ClearStatics();
            return;
        }

        // 模拟量移动（Unity 端再补一层小死区防抖）
        // 固件摇杆轴实测：jx = 前/后（+前），jy = 右/左（+右）；
        // Unity MoveInput 约定：x = 右(+)，y = 前(+)，所以这里交换两轴
        var mv = new Vector2(p.jy, p.jx);
        MoveInput = mv.magnitude < 0.08f ? Vector2.zero : mv;
        Sprint = mv.magnitude > 0.95f;

        EHeld = p.b1 != 0;
        EPressed = actionPressed;
        FHeld = EHeld;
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
            UpdatePointer();
        }
        if (orientationEnabled) WandAimUpdate();
        if(prev==null || prev.cal!=p.cal)
            Debug.Log($"[手柄] 姿态开关={orientationEnabled} cal={p.cal} 可校准={AimValid}");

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

    string wristStatus;
    float statusUntil;
    void WristMessage(string msg){
        wristStatus=msg;
        statusUntil=Time.unscaledTime+4;
        Debug.Log("[手柄] "+msg);
    }
#if UNITY_EDITOR
    [UnityEditor.MenuItem("三星堆/金杖四向校准（开始或取消）")]
    static void StartFromMenu(){
        if(!Application.isPlaying || !instance || UnityEditor.EditorApplication.isPaused){
            UnityEditor.EditorUtility.DisplayDialog("金杖校准","请先进入 Play 并取消暂停。","知道了");
            return;
        }
        instance.ToggleWrist();
    }
#endif
    void ToggleWrist(){
        if(stepIndex>=0){stepIndex=-1;WristMessage("已取消四向校准");return;}
        if(!orientationEnabled){WristMessage("请勾选 三星堆 / 手柄朝向传感器");return;}
        if(!Connected){WristMessage("未连接手柄，请检查 USB");return;}
        if(!AimValid){WristMessage("姿态未就绪，请握稳 3 秒后再按 K");return;}
        wandCalibStage=0;
        WristMessage("金杖四向校准已启动");
        PromptStep(0);
    }

    void WandAimUpdate(){
        if(stepIndex>=0){WristStep();return;}
        var kb=Keyboard.current;
        if(kb==null || !Connected)return;
        bool ctrl=kb.ctrlKey.isPressed;
        if(ctrl && !kb.shiftKey.isPressed && kb.f6Key.wasPressedThisFrame && AimValid)RecenterAim();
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
                    if (wandCalibStage == 1) accUpSum += LastAccelG * Time.unscaledDeltaTime;
                    else accDownSum += LastAccelG * Time.unscaledDeltaTime;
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
        if(accUpSum.magnitude<.8f || accDownSum.magnitude<.8f ||
           Vector3.Dot(accUpSum.normalized,accDownSum.normalized)>-.9f){
            StartCoroutine(CampaignReturn.Show("上下姿势未对齐，请重新竖起手柄按 Ctrl+Shift+F7",4f));
            return;
        }
        wristMapped=false;
        PlayerPrefs.SetInt("Wand.wrist",0);
        WandShaftAxis=(accUpSum.normalized-accDownSum.normalized).normalized;
        centered=false;
        WandShaftValid = true;
        PlayerPrefs.SetFloat("WandShaft.x", WandShaftAxis.x);
        PlayerPrefs.SetFloat("WandShaft.y", WandShaftAxis.y);
        PlayerPrefs.SetFloat("WandShaft.z", WandShaftAxis.z);
        PlayerPrefs.SetInt("WandShaft.valid", 1);
        PlayerPrefs.Save();
        StartCoroutine(CampaignReturn.Show("杖轴已保存，请指向正前方按 Ctrl+F6 归中",5f));
    }

    // Map measured wrist rotations in sensor-local coordinates to view yaw / pitch.
    // The two axes need not coincide with the PCB axes or be exactly orthogonal.
    Quaternion restPose;
    Vector3 rightMap, upMap;
    bool wristMapped;
    bool invertWristPitch;
#if UNITY_EDITOR
    [UnityEditor.MenuItem("三星堆/反转手柄上下方向")]
    static void TogglePitch(){
        if(!instance || !instance.wristMapped) return;
        instance.invertWristPitch=!instance.invertWristPitch;
        PlayerPrefs.SetInt("Wand.manualPitchFlipV2",instance.invertWristPitch?1:0);
        PlayerPrefs.Save();
        instance.WristMessage(instance.invertWristPitch?"手柄上下已反转":"手柄上下已恢复");
    }
#endif
    int stepIndex = -1;
    float stepTime;
    int samples;
    Quaternion anchor;
    Vector3 sum;
    readonly Quaternion[] poses = new Quaternion[5];
    static readonly string[] directions = {"正前方","向上","向下","向左","向右"};

    internal static Vector3 RotationDelta(Quaternion from, Quaternion to)
    {
        var q=(Quaternion.Inverse(from)*to).normalized;
        if(q.w<0)q=new Quaternion(-q.x,-q.y,-q.z,-q.w);
        var v=new Vector3(q.x,q.y,q.z);
        return v.normalized*(2f*Mathf.Atan2(v.magnitude,q.w)*Mathf.Rad2Deg);
    }

    internal static bool FitWrist(Quaternion[] poses,out Vector3 right,out Vector3 up)
    {
        right=up=Vector3.zero;
        var u=RotationDelta(poses[0],poses[1]);
        var d=RotationDelta(poses[0],poses[2]);
        var l=RotationDelta(poses[0],poses[3]);
        var r=RotationDelta(poses[0],poses[4]);
        foreach(var v in new[]{u,d,l,r})if(v.magnitude<8 || v.magnitude>55)return false;
        if(Vector3.Dot(u.normalized,d.normalized)>-.65f || Vector3.Dot(l.normalized,r.normalized)>-.65f)return false;
        var x=(r-l).normalized;
        var y=(u-d).normalized;
        float dot=Vector3.Dot(x,y);
        if(Mathf.Abs(dot)>.55f)return false;
        right=(x-y*dot)/(1-dot*dot)*Mathf.Clamp(24f/((r-l).magnitude*.5f),.85f,1.6f);
        up=(y-x*dot)/(1-dot*dot)*Mathf.Clamp(24f/((u-d).magnitude*.5f),.85f,1.6f);
        return true;
    }

    static Vector3 ReadMap(string key) => new Vector3(PlayerPrefs.GetFloat(key+"X"),PlayerPrefs.GetFloat(key+"Y"),PlayerPrefs.GetFloat(key+"Z"));
    static void SaveMap(string key,Vector3 v){
        PlayerPrefs.SetFloat(key+"X",v.x);
        PlayerPrefs.SetFloat(key+"Y",v.y);
        PlayerPrefs.SetFloat(key+"Z",v.z);
    }

    void PromptStep(int index){
        stepIndex=index;
        samples=0;sum=Vector3.zero;stepTime=0;
        string motion=index==0?"指向正前方":("从正前方"+directions[index]+"转约 20°");
        StartCoroutine(CampaignReturn.Show($"金杖校准 {index+1}/5 · {motion}\n保持握姿，停稳等下一条提示",3.1f));
    }

    void WristStep(){
        if(!AimValid){
            stepIndex=-1;
            StartCoroutine(CampaignReturn.Show("手柄姿态未就绪，握稳后重新校准",3f));
            return;
        }
        stepTime+=Time.unscaledDeltaTime;
        if(stepTime<2f)return;
        if(samples==0)anchor=aimQuat.normalized;
        var delta=RotationDelta(anchor,aimQuat);
        if(delta.magnitude>4f){PromptStep(stepIndex);return;}
        sum+=delta;
        samples++;
        if(stepTime<2.65f || samples<5)return;
        var mean=sum/samples;
        poses[stepIndex]=anchor*Quaternion.AngleAxis(mean.magnitude,mean.normalized);
        Debug.Log($"[手柄] 金杖校准 {directions[stepIndex]} {RotationDelta(poses[0],poses[stepIndex])}");
        if(stepIndex<4){PromptStep(stepIndex+1);return;}
        stepIndex=-1;
        if(!FitWrist(poses,out var x,out var y) || !Camera.main){
            WristMessage("方向重叠或幅度不足，按 K 重试");
            StartCoroutine(CampaignReturn.Show("动作幅度不足或方向重叠，保留旧设置\n回正后按 Ctrl+Shift+F6 重试",4f));
            return;
        }
        invertWristPitch=false;
        PlayerPrefs.SetInt("Wand.manualPitchFlipV2",invertWristPitch?1:0);
        rightMap=x;upMap=y;wristMapped=true;
        SaveMap("Wand.right",x);SaveMap("Wand.up",y);
        PlayerPrefs.SetInt("Wand.wrist",1);
        PlayerPrefs.Save();
        reference=Camera.main.transform.rotation;
        restPose=poses[0];centered=true;
        SetStaffOffset(Camera.main.transform);
        WristMessage("四向校准已保存，请回正手柄");
        StartCoroutine(CampaignReturn.Show("四向校准已保存 · 请回正手柄\n需要重新对准时按 Ctrl+F6",4f));
    }

    bool tuning, centered;
    float horizontal, vertical, gain, smoothing;
    Quaternion neutral, reference;
    Vector3 filtered;

    // Firmware world is right-handed, Z up. Swap Y/Z after rotating the physical shaft.
    internal static Vector3 ShaftWorld(Quaternion pose, Vector3 shaft)
    {
        var v = pose.normalized * shaft.normalized;
        return new Vector3(v.x,v.z,v.y);
    }

    internal static Vector3 Adjust(Vector3 local, float yaw, float pitch, float sensitivity)
    {
        var swing = Quaternion.FromToRotation(Vector3.forward,local);
        return Quaternion.Euler(-pitch,yaw,0) *
            (Quaternion.SlerpUnclamped(Quaternion.identity,swing,sensitivity)*Vector3.forward);
    }

    Quaternion staffOffset = Quaternion.identity;
    float trimAtZeroX, trimAtZeroY;
    internal static int CenterVersion { get; private set; }
    internal static bool ReadPose(out Quaternion pose)
    {
        pose = instance ? instance.aimQuat.normalized : Quaternion.identity;
        return instance && AimValid && instance.stepIndex<0 && wandCalibStage==0 &&
               Environment.TickCount-instance.lastArriveTick<150;
    }

    internal static void ZeroStaff(Camera view)
    {
        if(!instance || !AimValid || !view)return;
        var w=instance;
        w.Center(view,ShaftWorld(w.aimQuat,WandShaftValid ? WandShaftAxis : w.AimAxis));
        w.WristMessage("金杖已归中 · Ctrl+F6 可随时重新对准");
    }

    void SetStaffOffset(Transform eye)
    {
        staffOffset=CampaignTool.CenterOffset(eye);
        trimAtZeroX=horizontal;
        trimAtZeroY=vertical;
        staffLocal=Vector3.forward;
        CenterVersion++;
    }

    Vector3 staffLocal = Vector3.forward;

    // Recover the sensor's physical axes from the calibrated dual basis.
    // Use a rigid rotation, not the per-axis sensitivity inferred from the 20 degree prompts.
    internal static Vector3 PhysicalSwing(Quaternion delta, Vector3 right, Vector3 up, bool flip)
    {
        var rollAxis = Vector3.Cross(right, up).normalized;
        if (rollAxis.sqrMagnitude < .9f) return Vector3.forward;
        var yawAxis = Vector3.Cross(up, rollAxis).normalized;
        var pitchAxis = Vector3.Cross(rollAxis, yawAxis);
        var v = delta.normalized * rollAxis;
        return new Vector3(-Vector3.Dot(v, pitchAxis), (flip ? -1f : 1f) * Vector3.Dot(v, yawAxis),
            Vector3.Dot(v, rollAxis)).normalized;
    }

    internal static Vector3 StaffDirection(Transform eye)
    {
        if(!AimValid || !instance || !instance.centered) return eye.forward;
        return eye.rotation * (instance.staffOffset * instance.staffLocal);
    }

    internal static Vector3 WristForward(float yaw,float pitch,bool flip=false)
    {
        // Positive calibrated pitch points up. Unity rotates +Z downward for positive X.
        return Quaternion.Euler(flip ? pitch : -pitch,yaw,0)*Vector3.forward;
    }

    void UpdatePointer()
    {
        var cam=Camera.main;
        if(!cam) return;
        var raw=ShaftWorld(aimQuat, WandShaftValid ? WandShaftAxis : AimAxis);
        if(!centered){
            if(!wristMapped && Mathf.Abs(raw.y)>.98f){ AimDirection=cam.transform.forward; return; }
            Center(cam,raw);
        }
        var local=wristMapped ? Vector3.forward : Quaternion.Inverse(neutral)*raw;
        if(wristMapped){
            var delta=RotationDelta(restPose,aimQuat);
            float yaw=Vector3.Dot(delta,rightMap);
            float pitch=Mathf.Clamp(Vector3.Dot(delta,upMap),-89f,89f);
            local=WristForward(yaw,pitch,invertWristPitch);
        }
        var physical=wristMapped ? PhysicalSwing(Quaternion.Inverse(restPose)*aimQuat,rightMap,upMap,invertWristPitch) : local;
        // Apply only the calibrated orientation and fixed trim, with no gain or extra lag.
        staffLocal=Quaternion.Euler(trimAtZeroY-vertical,horizontal-trimAtZeroX,0f)*physical;
        var desired=reference*Adjust(local,horizontal,vertical,gain);
        filtered=Vector3.Slerp(filtered,desired,smoothing<=0 ? 1 : 1-Mathf.Exp(-Time.unscaledDeltaTime/smoothing));
        AimDirection=filtered.normalized;
    }

    void Center(Camera cam,Vector3 raw)
    {
        restPose=aimQuat.normalized;
        if(!wristMapped)neutral=Quaternion.LookRotation(raw,Vector3.up);
        reference=cam.transform.rotation;
        SetStaffOffset(cam.transform);
        filtered=AimDirection=reference*Adjust(Vector3.forward,horizontal,vertical,gain);
        centered=true;
    }

    void Tune(Keyboard kb)
    {
        if(kb.ctrlKey.isPressed && kb.tKey.wasPressedThisFrame)tuning=!tuning;
        if(!tuning)return;
        bool step=kb.leftArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame ||
            kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame ||
            kb.pageUpKey.wasPressedThisFrame || kb.pageDownKey.wasPressedThisFrame ||
            kb.leftBracketKey.wasPressedThisFrame || kb.rightBracketKey.wasPressedThisFrame ||
            kb.homeKey.wasPressedThisFrame;
        if(!step)return;
        horizontal=Mathf.Clamp(horizontal+(kb.rightArrowKey.wasPressedThisFrame ? .5f:0)-(kb.leftArrowKey.wasPressedThisFrame ? .5f:0),-30,30);
        vertical=Mathf.Clamp(vertical+(kb.upArrowKey.wasPressedThisFrame ? .5f:0)-(kb.downArrowKey.wasPressedThisFrame ? .5f:0),-30,30);
        gain=Mathf.Clamp(gain+(kb.pageUpKey.wasPressedThisFrame ? .05f:0)-(kb.pageDownKey.wasPressedThisFrame ? .05f:0),.5f,1.5f);
        smoothing=Mathf.Clamp(smoothing+(kb.rightBracketKey.wasPressedThisFrame ? .01f:0)-(kb.leftBracketKey.wasPressedThisFrame ? .01f:0),0,.15f);
        if(kb.homeKey.wasPressedThisFrame){horizontal=vertical=0; gain=1; smoothing=.04f;}
        PlayerPrefs.SetFloat("Wand.trimX",horizontal);
        PlayerPrefs.SetFloat("Wand.trimY",vertical);
        PlayerPrefs.SetFloat("Wand.gain",gain);
        PlayerPrefs.SetFloat("Wand.smooth",smoothing);
        PlayerPrefs.Save();
    }

    void AlignWandToCamera(Camera cam)
    {
        var raw=ShaftWorld(aimQuat,WandShaftValid ? WandShaftAxis : AimAxis);
        if(!wristMapped && Mathf.Abs(raw.y)>.95f){
            StartCoroutine(CampaignReturn.Show("请将手柄指向正前方，再按 Ctrl+F6",2f));
            return;
        }
        Center(cam,raw);
        StartCoroutine(CampaignReturn.Show("手柄已归中 · Ctrl+T 微调指向",2f));
    }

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
        AlignWandToCamera(cam);
    }

    // 调试模式左下角状态条：手柄链路是否正常，一眼可查
    void OnGUI()
    {
        if(stepIndex>=0 || (Time.unscaledTime<statusUntil && !string.IsNullOrEmpty(wristStatus))){
            string msg=stepIndex<0?wristStatus:
                $"金杖校准 {stepIndex+1}/5   {directions[stepIndex]}   {(stepTime<2f?"摆好姿势":"保持不动")}   K 取消";
            var style=new GUIStyle(GUI.skin.box){alignment=TextAnchor.MiddleCenter,fontSize=18};
            GUI.Box(new Rect((Screen.width-440)*.5f,16,440,48),msg,style);
        }
        if(tuning){
            GUI.Box(new Rect(16,40,450,138),"手柄指向微调   Ctrl+T 关闭 · 自动保存");
            GUI.Label(new Rect(32,66,425,110),
                $"方向键   水平 {horizontal:F1}°    垂直 {vertical:F1}°    每次 0.5°\n"+
                $"PgUp/PgDn   灵敏度 {gain:F2}     [ ]   平滑 {smoothing*1000:F0} ms\n"+
                "Home 恢复默认    Ctrl+F6 正前方归中\n"+
                (!orientationEnabled ? "请勾选 三星堆 / 手柄朝向传感器" : !AimValid ? "等待手柄姿态数据" :
                wristMapped ? "四向校准已启用" : WandShaftValid ? "杖轴已标定" : "杖尖朝上、朝下各按一次 Ctrl+Shift+F7"));
        }
        if (!DebugMode.Enabled) return;
        var r = new Rect(12f, Screen.height - 30f, 820f, 24f);
        GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = Connected ? new Color(0.4f, 1f, 0.55f) : new Color(0.7f, 0.7f, 0.7f);
        GUI.Label(new Rect(r.x + 8f, r.y + 2f, r.width - 16f, 20f),
            Connected
                ? (AimValid
                    ? $"手柄: 已连接 · 指向有效·杖轴{(wristMapped ? "四向已标定" : WandShaftValid ? "已标定" : "未标定(Ctrl+F7)")}  Aim=({AimDirection.x:+0.00;-0.00},{AimDirection.y:+0.00;-0.00},{AimDirection.z:+0.00;-0.00})（摇杆移动 按钮一=抓取/拾取/推门/金杖 侧键2=跳跃/长按归中）"
                    : orientationEnabled
                        ? "手柄: 已连接 · BMI270 标定中（开机保持握稳 3 秒）"
                        : "手柄: 已连接 · 朝向传感器已关闭 · 使用相机视线瞄准")
                : "手柄: 未连接（USB 串口自动扫描中，插入固件后自动接管，键鼠不受影响）");
        GUI.color = Color.white;
    }
}
