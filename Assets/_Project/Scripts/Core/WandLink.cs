using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

/// <summary>
/// 自制手柄（ESP32-C3 SuperMini + BMI270 + 双轴摇杆 + 2×轻触 + 微动扳机）的 UDP 链路。
/// 固件：Tools/Wand/WandFirmware（50Hz 一行 JSON → 本机 UDP 9752）。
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
public sealed class WandLink : MonoBehaviour
{
    public const int ListenPort = 9752;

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

    [Serializable]
    public class Packet
    {
        public float jx, jy;
        public int trig, b1, b2, cal;
        public float qw, qx, qy, qz;
    }

    readonly object gate = new object();
    Packet latest;
    bool hasLatest;
    int lastArriveTick = int.MinValue;

    UdpClient udp;
    Thread thread;
    volatile bool running;
    bool loggedConnect;

    Packet prev;                          // 上一帧按键状态（算按下沿）
    float b2HeldTime;
    bool recenteredThisHold;
    Quaternion recenterOffset = Quaternion.identity;
    Quaternion aimQuat = Quaternion.identity;
    bool aimHas;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var go = new GameObject("WandLink");
        DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideAndDontSave;
        go.AddComponent<WandLink>();
    }

    void OnEnable()
    {
        try
        {
            udp = new UdpClient(ListenPort);
            running = true;
            thread = new Thread(ThreadLoop) { IsBackground = true };
            thread.Start();
            Debug.Log("[手柄] UDP " + ListenPort + " 监听中，等待固件数据（Tools/Wand/WandFirmware，0.5s 断流自动回键鼠）");
        }
        catch (Exception e)
        {
            Debug.LogWarning("[手柄] UDP 端口 " + ListenPort + " 打不开：" + e.Message + "（不影响无手柄调试）");
        }
    }

    void OnDisable()
    {
        running = false;
        udp?.Close();
        thread?.Join(300);
        udp = null;
        thread = null;
        Connected = AimValid = false;
        ClearStatics();
    }

    static void ClearStatics()
    {
        MoveInput = Vector2.zero;
        EHeld = EPressed = FHeld = JumpPressed = false;
        AimDirection = Vector3.forward;
    }

    void ThreadLoop()
    {
        var remote = new IPEndPoint(IPAddress.Any, 0);
        while (running)
        {
            try
            {
                var bytes = udp.Receive(ref remote);
                var text = System.Text.Encoding.UTF8.GetString(bytes);
                Packet p;
                try { p = JsonUtility.FromJson<Packet>(text); } catch { continue; }
                if (p == null) continue;
                lock (gate)
                {
                    latest = p;
                    hasLatest = true;
                    lastArriveTick = Environment.TickCount;
                }
            }
            catch (SocketException) { if (running) Thread.Sleep(50); }
            catch (ObjectDisposedException) { return; }
            catch (Exception) { /* 坏包丢弃 */ }
        }
    }

    void Update()
    {
        Packet p;
        bool has;
        int arrive;
        lock (gate) { p = latest; has = hasLatest; arrive = lastArriveTick; }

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
        var mv = new Vector2(p.jx, p.jy);
        MoveInput = mv.magnitude < 0.08f ? Vector2.zero : mv;
        Sprint = mv.magnitude > 0.95f;

        bool trig = p.trig != 0;
        EHeld = trig;
        EPressed = trig && prev.trig == 0;
        FHeld = p.b1 != 0;
        JumpPressed = p.b2 != 0 && prev.b2 == 0;

        // 侧键2 长按 0.8s = 指向归中（对准当前视线）
        if (p.b2 != 0)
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

        AimValid = p.cal != 0;
        if (AimValid)
        {
            aimQuat = new Quaternion(p.qw, p.qx, p.qy, p.qz);
            aimHas = true;
            AimDirection = aimHas
                ? (recenterOffset * aimQuat * AimAxis.normalized).normalized
                : AimDirection;
        }

        prev = p;
    }

    void RecenterAim()
    {
        var cam = Camera.main;
        if (cam == null || !aimHas) return;
        recenterOffset = Quaternion.Inverse(aimQuat) * Quaternion.LookRotation(cam.transform.forward);
        Debug.Log("[手柄] 指向已归中（对准当前视线方向）");
    }

    // 调试模式左下角状态条：手柄链路是否正常，一眼可查
    void OnGUI()
    {
        if (!DebugMode.Enabled) return;
        var r = new Rect(12f, Screen.height - 30f, 560f, 24f);
        GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = Connected ? new Color(0.4f, 1f, 0.55f) : new Color(0.7f, 0.7f, 0.7f);
        GUI.Label(new Rect(r.x + 8f, r.y + 2f, r.width - 16f, 20f),
            Connected
                ? (AimValid
                    ? "手柄: 已连接 · 指向有效（摇杆移动 扳机=抓取 侧键1=金杖 侧键2=跳跃/长按归中）"
                    : "手柄: 已连接 · BMI270 标定中（开机保持握稳 3 秒）")
                : "手柄: 未连接（UDP 9752，插入固件后自动接管，键鼠不受影响）");
        GUI.color = Color.white;
    }
}
