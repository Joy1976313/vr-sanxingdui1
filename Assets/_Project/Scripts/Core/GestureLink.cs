using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

/// <summary>
/// 手势识别链路（MediaPipe 摄像头手势 → UDP → Unity），与 GazeTracker 同构：
/// Python 宿主（Tools/Gesture/main.py）每帧发 {"g":"Open_Palm","conf":…,"ts":…}
/// 到 127.0.0.1:9755，g 为防抖确认后的英文类别（Closed_Fist/Open_Palm/…/None）。
/// 本组件监听并暴露静态可读状态，玩法侧用"当前值 vs 上一帧值"做边沿判定
/// （首个用法：GoldenMaskWearable 两步佩戴——张开手掌拿起、握拳戴上）。
/// 全局单例跨场景存活；调试模式（F1）下左下角显示状态条（手柄状态条上方）。
/// </summary>
[DefaultExecutionOrder(-60)]
public sealed class GestureLink : MonoBehaviour
{
    public const int DefaultPort = 9755;
    const float StaleSeconds = 1.0f;   // 超过该时长没收到包 = 宿主离线

    public static GestureLink Instance { get; private set; }

    [Serializable]
    struct Packet { public string g; public int h; public double conf, ts, arriveMono; }

    static double MonoNow() => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

    readonly object gate = new object();
    Packet latest;
    bool hasPacket;
    UdpClient client;
    Thread reader;
    volatile bool running;
    long packetsTotal;
    int firstLogged;

    double lastArriveMono = double.NegativeInfinity;
    double lastHandSeenMono = double.NegativeInfinity;
    string lastRealGesture = "None";            // 最近一次非 None 的确认手势（状态条保持显示用）
    double lastRealTime = double.NegativeInfinity;
    bool lastHasHand;                            // 最近一包：手是否在画面（分类抖空时仍算有手）

    /// <summary>最近确认的手势（英文类别，宿主离线时保留最后值；用 Connected 判断新鲜度）。</summary>
    public string Current { get; private set; } = "None";
    /// <summary>当前手势的识别置信度。</summary>
    public double Confidence { get; private set; }
    /// <summary>UDP 数据是否新鲜（Python 宿主在线）。</summary>
    public bool Connected => MonoNow() - lastArriveMono < StaleSeconds;
    /// <summary>画面里此刻是否有手（数据新鲜，且手在画面或手势非 None——分类抖空仍算有手）。</summary>
    public bool HandVisible => Connected && (Current != "None" || lastHasHand);
    /// <summary>距最后一次看到手过了多少秒（玩法做"手离开画面"宽限判定用）。</summary>
    public float SecondsSinceHandSeen => MonoNow() - lastHandSeenMono < 0 ? float.MaxValue : (float)(MonoNow() - lastHandSeenMono);
    /// <summary>状态条显示用手势：手势丢失 0.8s 内保持显示上一个（抗识别抖动闪烁）。</summary>
    public string DisplayGesture
    {
        get
        {
            if (Current != "None") return Current;
            return MonoNow() - lastRealTime < HoldSeconds ? lastRealGesture : "None";
        }
    }
    const double HoldSeconds = 0.8;

    /// <summary>累计收到的合法包数（状态栏显示）。</summary>
    public long PacketsTotal => packetsTotal;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var existing = FindFirstObjectByType<GestureLink>();
        if (existing != null) { Instance = existing; return; }
        var host = new GameObject("GestureLink (auto)");
        DontDestroyOnLoad(host);
        host.AddComponent<GestureLink>();
    }

    void OnEnable()
    {
        Instance = this;
        running = true;
        reader = new Thread(ReadLoop) { IsBackground = true, Name = "GestureLink.Udp" };
        reader.Start();
    }

    void OnDisable()
    {
        if (Instance == this) Instance = null;
        running = false;
        try { client?.Close(); } catch { /* 已关闭 */ }
        if (reader != null) reader.Join(500);
        reader = null;
    }

    void ReadLoop()
    {
        try { client = new UdpClient(DefaultPort); }
        catch (Exception e)
        {
            Debug.LogWarning("[手势] UDP 端口 " + DefaultPort + " 打不开（被占用？）：" + e.Message);
            return;
        }
        Debug.Log("[手势] 已在 UDP " + DefaultPort + " 监听，等待 Python 手势宿主数据…");
        while (running)
        {
            try
            {
                IPEndPoint remote = null;
                var data = client.Receive(ref remote);
                var p = JsonUtility.FromJson<Packet>(System.Text.Encoding.ASCII.GetString(data));
                p.arriveMono = MonoNow();
                if (string.IsNullOrEmpty(p.g)) p.g = "None";
                lock (gate)
                {
                    latest = p;
                    hasPacket = true;
                    packetsTotal++;
                }
                if (System.Threading.Interlocked.Exchange(ref firstLogged, 1) == 0)
                    Debug.Log("[手势] 已收到首个 UDP 包 — 通道打通（调试模式左下角有状态条）");
            }
            catch (SocketException) { if (running) Thread.Sleep(50); }
            catch (Exception) { /* 坏包直接丢弃 */ }
        }
    }

    void Update()
    {
        Packet p;
        bool h;
        lock (gate) { p = latest; h = hasPacket; }
        if (!h) return;
        lastArriveMono = p.arriveMono;
        Current = p.g;
        Confidence = p.conf;
        lastHasHand = p.h != 0;
        if (p.g != "None")
        {
            lastHandSeenMono = p.arriveMono;
            lastRealGesture = p.g;
            lastRealTime = p.arriveMono;
        }
    }

    void OnGUI()
    {
        if (!DebugMode.Enabled) return;
        var r = new Rect(12f, Screen.height - 58f, 560f, 24f);   // 手柄状态条（底部 -30）上方一行
        GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        string msg;
        if (!Connected)
            msg = "手势: 未收到数据 — 启动 Python 宿主（Tools/Gesture/main.py，UDP→" + DefaultPort + "）";
        else if (!HandVisible)
            msg = "手势: 已连接 · 画面里没有手（None）";
        else if (Current == "None")
            msg = "手势: 已连接 · 手在画面但手势未识别——保持 " + GestureName(DisplayGesture) + "（抗抖）";
        else
            msg = "手势: 已连接 · 当前=" + GestureName(DisplayGesture) + " (" + Current + ") · 置信度 " +
                  Confidence.ToString("F2") + " · 共 " + packetsTotal + " 包";
        GUI.color = Connected ? (HandVisible ? new Color(.42f, .85f, .45f) : new Color(1f, .78f, .25f)) : new Color(.6f, .6f, .6f);
        GUI.Label(new Rect(r.x + 8f, r.y + 2f, r.width - 16f, 20f), msg);
        GUI.color = Color.white;
    }

    static string GestureName(string category) => category switch
    {
        "Closed_Fist" => "握拳",
        "Open_Palm" => "五指张开",
        "Pointing_Up" => "食指向上",
        "Thumb_Down" => "拇指向下",
        "Thumb_Up" => "拇指向上",
        "Victory" => "剪刀手",
        "ILoveYou" => "我爱你手势",
        _ => "无手势",
    };
}
