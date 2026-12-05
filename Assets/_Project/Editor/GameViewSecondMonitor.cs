using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEditor;
using UnityEngine;

// 把 Game 窗口投到副屏（外接/眼镜屏）：进入 Play 时自动移动并最大化，
// 也可通过 Tools > 副屏播放 菜单手动触发。
[InitializeOnLoad]
static class GameViewSecondMonitor
{
    const string PrefKey = "GameViewSecondMonitor.Enabled";

    struct Monitor
    {
        public Rect bounds; // OS 物理像素坐标
        public bool primary;
    }

    static bool Enabled
    {
        get => EditorPrefs.GetBool(PrefKey, true);
        set => EditorPrefs.SetBool(PrefKey, value);
    }

    static GameViewSecondMonitor() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

    static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode && Enabled) MoveToSecondary(false);
    }

    [MenuItem("Tools/副屏播放/立即把 Game 窗口移到副屏 %&g")]
    static void MoveToSecondaryMenu() => MoveToSecondary(true);

    [MenuItem("Tools/副屏播放/把 Game 窗口移回主屏")]
    static void MoveBackMenu()
    {
        var window = FindGameView();
        if (window == null) { Debug.LogWarning("[副屏播放] 没有找到 Game 窗口"); return; }
        window.Show();
        var primary = GetScreens().FirstOrDefault(s => s.primary);
        var os = primary.bounds.width > 0 ? primary.bounds : new Rect(0, 0, 1920, 1080);
        var gui = GuiRectOf(os);
        window.position = new Rect(gui.x + (gui.width - 1280) / 2f, gui.y + (gui.height - 720) / 2f, 1280, 720);
        window.Focus();
    }

    [MenuItem("Tools/副屏播放/播放时自动移到副屏")]
    static void ToggleAuto()
    {
        Enabled = !Enabled;
        Debug.Log($"[副屏播放] 播放时自动移到副屏：{(Enabled ? "开" : "关")}");
    }

    [MenuItem("Tools/副屏播放/播放时自动移到副屏", true)]
    static void ToggleAutoValidate() => Menu.SetChecked("Tools/副屏播放/播放时自动移到副屏", Enabled);

    static void MoveToSecondary(bool verbose)
    {
        try
        {
            var screens = GetScreens();
            if (verbose)
                Debug.Log("[副屏播放] 当前显示器：" + string.Join("；",
                    screens.Select(s => $"{(s.primary ? "主屏" : "副屏")}{s.bounds}")));
            if (screens.Length < 2)
            {
                Debug.LogWarning(screens.Length == 0
                    ? "[副屏播放] 屏幕枚举失败，请把这条日志反馈给开发"
                    : "[副屏播放] 只检测到 1 块屏幕：请确认眼镜屏已通电、HDMI 线插好，并在 Windows 显示设置中选择“扩展这些显示器”");
                return;
            }
            var target = screens.FirstOrDefault(s => !s.primary);
            if (target.bounds.width <= 0) target = screens[1];

            var window = FindGameView();
            if (window == null)
            {
                Debug.LogWarning("[副屏播放] 没有找到 Game 窗口，请先打开 Window > General > Game");
                return;
            }
            window.Show(); // 停靠中的 Game 视图会先变成浮动窗口
            var placed = TryPlaceOnMonitor(window, target.bounds, verbose);
            TryMaximize(window); // 等效 Shift+Space，隐藏标题栏和标签
            window.Focus();
            if (verbose)
                Debug.Log(placed
                    ? $"[副屏播放] Game 窗口已投到副屏并最大化 (副屏物理范围 {target.bounds})"
                    : $"[副屏播放] 未能确认窗口落在副屏（当前 {window.position}）。若没投过去，请手动把 Game 标签拖到副屏按 Shift+Space，布局会被记住");
        }
        catch (Exception e)
        {
            Debug.LogWarning("[副屏播放] 自动移动失败，可手动把 Game 标签拖到副屏再按 Shift+Space 最大化。原因：" + e);
        }
    }

    static bool TryPlaceOnMonitor(EditorWindow window, Rect osRect, bool verbose)
    {
        // 候选 1：用 ScreenToGUIPoint 把 OS 物理坐标换算成编辑器窗口坐标（处理 DPI 缩放）
        var candidates = new List<Rect> { GuiRectOf(osRect) };
        // 候选 2：原始物理像素（部分版本 window.position 直接就是物理坐标）
        if (Mathf.Abs(candidates[0].width - osRect.width) > 1f) candidates.Add(osRect);

        foreach (var candidate in candidates)
        {
            try
            {
                window.position = candidate;
                // 用 GUIToScreenPoint 把窗口中心换算回 OS 物理坐标，验证确实落在副屏内
                var center = EditorGUIUtility.GUIToScreenPoint(window.position.center);
                if (osRect.Contains(center))
                {
                    if (verbose) Debug.Log($"[副屏播放] 窗口已落位：编辑器坐标 {candidate} → OS 坐标 {center}");
                    return true;
                }
                if (verbose) Debug.Log($"[副屏播放] 候选 {candidate} 的窗口中心落在了 {center}，不在副屏内，尝试下一个候选");
            }
            catch (Exception e) { if (verbose) Debug.LogWarning("[副屏播放] 候选位置设置失败：" + e.Message); }
        }
        return false;
    }

    static Rect GuiRectOf(Rect osRect)
    {
        var tl = EditorGUIUtility.ScreenToGUIPoint(new Vector2(osRect.xMin, osRect.yMin));
        var br = EditorGUIUtility.ScreenToGUIPoint(new Vector2(osRect.xMax, osRect.yMax));
        return Rect.MinMaxRect(Mathf.Min(tl.x, br.x), Mathf.Min(tl.y, br.y), Mathf.Max(tl.x, br.x), Mathf.Max(tl.y, br.y));
    }

    static EditorWindow FindGameView() =>
        Resources.FindObjectsOfTypeAll<EditorWindow>()
            .FirstOrDefault(w => w.GetType().Name == "GameView");

    static void TryMaximize(EditorWindow window)
    {
        try
        {
            var layout = typeof(EditorWindow).Assembly.GetType("UnityEditor.WindowLayout");
            var method = layout?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "Maximize"
                                     && m.GetParameters().Length == 1
                                     && m.GetParameters()[0].ParameterType.IsInstanceOfType(window));
            method?.Invoke(null, new object[] { window });
        }
        catch { /* 最大化失败不影响功能，窗口仍会覆盖副屏 */ }
    }

#if UNITY_EDITOR_WIN
    #region Win32 显示器枚举（无托管程序集依赖，返回物理像素坐标）

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr lprc, IntPtr dwData);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    static Monitor[] GetScreens()
    {
        var list = new List<Monitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMonitor, hdc, rect, data) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfoW(hMonitor, ref info))
            {
                list.Add(new Monitor
                {
                    bounds = new Rect(info.rcMonitor.Left, info.rcMonitor.Top,
                        info.rcMonitor.Right - info.rcMonitor.Left, info.rcMonitor.Bottom - info.rcMonitor.Top),
                    primary = (info.dwFlags & 0x1) != 0, // MONITORINFOF_PRIMARY
                });
            }
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }

    #endregion
#else
    static Monitor[] GetScreens() => Array.Empty<Monitor>();
#endif
}
