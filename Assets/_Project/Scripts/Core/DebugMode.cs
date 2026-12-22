using UnityEngine;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

/// <summary>
/// 全局调试模式（F1 开关）。每次进入 Play 默认为正式游玩：
/// 所有调试性显示都不出现（眼动落点球/状态条/准星、IMU 状态面板、跳关面板，
/// 出生点存取等调试按键也不生效）。
/// 按 F1 进入调试：上述内容恢复显示，右下角出现快捷键对照表；再按 F1 退出。
/// 各组件在自己绘制/响应前查询 DebugMode.Enabled 决定是否生效。
/// </summary>
public static class DebugMode
{
    public static bool Enabled { get; private set; }

    public static void Set(bool on)
    {
        if (Enabled == on) return;
        Enabled = on;
        Debug.Log(on
            ? "[调试] 进入调试模式：调试面板与眼动落点已显示（F1 退出，右下角有快捷键对照）"
            : "[调试] 退出调试模式，恢复正式游玩画面");
    }

    internal static void ResetToPlayMode() => Enabled = false;
}

/// <summary>常驻组件：监听 F1 切换调试模式，并在调试模式下绘制快捷键对照表。</summary>
[DefaultExecutionOrder(-200)]
public sealed class DebugModeController : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        DebugMode.ResetToPlayMode();   // 关闭域重载时静态状态会残留到下一次 Play，统一复位为正式游玩
        var go = new GameObject("DebugModeController");
        DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideAndDontSave;
        go.AddComponent<DebugModeController>();
    }

    void Update()
    {
        bool pressed = false;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        Keyboard kb = Keyboard.current;
        pressed = kb != null && kb.f1Key.wasPressedThisFrame;
#else
        pressed = Input.GetKeyDown(KeyCode.F1);
#endif
        if (pressed) DebugMode.Set(!DebugMode.Enabled);
    }

    // 快捷键对照表放右下角：避开 IMU 的左上面板、跳关面板和眼动的右上状态条
    void OnGUI()
    {
        if (!DebugMode.Enabled) return;
        var area = new Rect(Screen.width - 392f, Screen.height - 330f, 380f, 316f);
        GUI.color = new Color(0f, 0f, 0f, 0.65f);
        GUI.DrawTexture(area, Texture2D.whiteTexture);
        GUI.color = Color.white;
        GUI.Label(new Rect(area.x + 12f, area.y + 8f, area.width - 24f, 22f), "<b>调试模式 — 快捷键对照（F1 退出）</b>");
        string[] lines =
        {
            "F2  立体/单相机切换      [ ]  调瞳距",
            " ;  双目画面旋转 180°（倒像补偿）",
            "F4  桌面键鼠模式开关（见下）",
            "    WASD 移动 / 左Shift 冲刺 / 空格 跳跃 / E 抓取·推门",
            "手柄: 摇杆移动 扳机=抓取 侧键1=金杖 侧键2=跳跃/长按归中",
            "    Ctrl+F7 手柄指向对准前方  Ctrl+Shift+F7 重标杖三轴(竖举→前指+顶朝上)",
            "    Ctrl+F6 手柄指向归中",
            "F3  眼动标定（再按取消）",
            "F5  存当前位置为出生点   F9  传送到出生点",
            "F6  IMU 视角归中         F7  IMU 重新标定",
            "F8  IMU 状态面板         F12 暂停/恢复 IMU 追踪",
            "F10 跳关面板（仅编辑器） F11 眼动落点显隐",
        };
        for (int i = 0; i < lines.Length; i++)
            GUI.Label(new Rect(area.x + 12f, area.y + 34f + i * 21f, area.width - 24f, 21f), lines[i]);
        GUI.Label(new Rect(area.x + 12f, area.y + area.height - 32f, area.width - 24f, 30f),
                  "<i>调试关闭=正式游玩画面；F4桌面键鼠、手柄模式不受此限</i>");
    }
}
