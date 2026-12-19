using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug; // 与 System.Diagnostics.Debug 区分

/// <summary>
/// 眼动宿主进程管理：进入 Play 时自动以 --headless 模式拉起 Python 眼动程序
/// （conda 环境 3DTracker，无窗口、只跑算法并发 UDP），退出 Play 自动结束进程。
/// 设置：Tools > 眼动追踪 > 启动器设置（Python 路径 / 程序目录 / 摄像头编号 / 自动启动开关）。
/// 手动调试仍可在终端运行 main.py（带窗口）。
/// </summary>
[InitializeOnLoad]
public static class GazeHostLauncher
{
    const string PyKey = "GazeHost.PythonExe";
    const string DirKey = "GazeHost.ScriptDir";
    const string CamKey = "GazeHost.CamIndex";
    const string AutoKey = "GazeHost.AutoStart";
    const string PidKey = "GazeHost.PID";

    static string PythonExe => EditorPrefs.GetString(PyKey, @"D:\anaconda\envs\3DTracker\pythonw.exe");
    static string DefaultScriptDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Tools", "EyeTracker"));
    static string ScriptDir => EditorPrefs.GetString(DirKey, DefaultScriptDir);
    static int CamIndex => EditorPrefs.GetInt(CamKey, 0);
    static bool AutoStart => EditorPrefs.GetBool(AutoKey, true);

    static GazeHostLauncher()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (!AutoStart) return;
            if (state == PlayModeStateChange.ExitingEditMode) Start();
            if (state == PlayModeStateChange.EnteredEditMode) Kill();
        };
    }

    [MenuItem("Tools/眼动追踪/启动器设置")]
    static void OpenWindow() => EditorWindow.GetWindow<GazeHostWindow>("眼动启动器");

    public static void Start()
    {
        var py = PythonExe;
        var dir = ScriptDir;
        if (!File.Exists(py))
        {
            Debug.LogWarning("[眼动] Python 解释器不存在: " + py + " （Tools > 眼动追踪 > 启动器设置 里修改）");
            return;
        }
        if (!File.Exists(Path.Combine(dir, "main.py")))
        {
            Debug.LogWarning("[眼动] 找不到 " + Path.Combine(dir, "main.py") + "，请检查程序目录设置");
            return;
        }
        Kill(); // 防止重复拉起
        var psi = new ProcessStartInfo
        {
            FileName = py,
            Arguments = $"\"{Path.Combine(dir, "main.py")}\" --cam {CamIndex} --headless",
            WorkingDirectory = dir,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        try
        {
            var proc = Process.Start(psi);
            SessionState.SetInt(PidKey, proc?.Id ?? -1);
            Debug.Log($"[眼动] 已拉起眼动进程 (PID {proc?.Id}, 摄像头 {CamIndex}, 无窗口模式) —— 标定按 F3");
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[眼动] 启动失败: " + e.Message);
        }
    }

    public static void Kill()
    {
        int pid = SessionState.GetInt(PidKey, -1);
        if (pid <= 0) return;
        try
        {
            var pr = Process.GetProcessById(pid);
            if (!pr.HasExited)
            {
                pr.Kill(); // 眼动进程无子进程，普通 Kill 即可（Kill(bool) 在 Unity 的 API 档位不存在）
                Debug.Log("[眼动] 眼动宿主进程已结束");
            }
        }
        catch { /* 进程已退出 */ }
        SessionState.SetInt(PidKey, -1);
    }

    sealed class GazeHostWindow : EditorWindow
    {
        string py, dir;
        int cam;
        bool auto;

        void OnEnable()
        {
            py = EditorPrefs.GetString(PyKey, @"D:\anaconda\envs\3DTracker\pythonw.exe");
            dir = EditorPrefs.GetString(DirKey, DefaultScriptDir);
            cam = EditorPrefs.GetInt(CamKey, 0);
            auto = EditorPrefs.GetBool(AutoKey, true);
        }

        void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "进入 Play 时自动以无窗口模式拉起眼动程序（只发 UDP，不显示 OpenCV 窗口），退出 Play 自动结束。" +
                "手动调试仍可在终端运行 main.py（带窗口）。摄像头编号以你在选择界面里用过的一致。",
                MessageType.Info);
            py = EditorGUILayout.TextField("Python 解释器", py);
            dir = EditorGUILayout.TextField("程序目录", dir);
            cam = EditorGUILayout.IntField("摄像头编号", cam);
            auto = EditorGUILayout.Toggle("Play 时自动启动", auto);
            if (GUILayout.Button("保存设置")) Save();
            EditorGUILayout.Space();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("测试启动")) { Save(); Start(); }
            if (GUILayout.Button("测试停止")) Kill();
            if (GUILayout.Button("扫描可用摄像头")) { Save(); CameraScanUtility.ScanAndShow(py, "眼动追踪"); }
            GUILayout.EndHorizontal();
        }

        void Save()
        {
            EditorPrefs.SetString(PyKey, py);
            EditorPrefs.SetString(DirKey, dir);
            EditorPrefs.SetInt(CamKey, cam);
            EditorPrefs.SetBool(AutoKey, auto);
        }
    }
}
