using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug; // 与 System.Diagnostics.Debug 区分

/// <summary>
/// 手势宿主进程管理：进入 Play 时自动以 --headless 模式拉起 Tools/Gesture/main.py
/// （MediaPipe 摄像头手势识别，无窗口、只发 UDP → 9755），退出 Play 自动结束进程。
/// 与 GazeHostLauncher（眼动）同构。设置：Tools > 手势识别 > 启动器设置。
/// 首次使用需在 Python 环境里安装 mediapipe：见 Tools/Gesture/README.md。
/// </summary>
[InitializeOnLoad]
public static class GestureHostLauncher
{
    const string PyKey = "GestureHost.PythonExe";
    const string DirKey = "GestureHost.ScriptDir";
    const string CamKey = "GestureHost.CamIndex";
    const string AutoKey = "GestureHost.AutoStart";
    const string PidKey = "GestureHost.PID";

    static string PythonExe => EditorPrefs.GetString(PyKey, @"D:\anaconda\envs\3DTracker\pythonw.exe");
    static string DefaultScriptDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Tools", "Gesture"));
    static string ScriptDir => EditorPrefs.GetString(DirKey, DefaultScriptDir);
    static int CamIndex => EditorPrefs.GetInt(CamKey, 1);   // 默认 1，避开眼动仪的 0
    static bool AutoStart => EditorPrefs.GetBool(AutoKey, true);

    static GestureHostLauncher()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (!AutoStart) return;
            if (state == PlayModeStateChange.ExitingEditMode) Start();
            if (state == PlayModeStateChange.EnteredEditMode) Kill();
        };
    }

    [MenuItem("Tools/手势识别/启动器设置")]
    static void OpenWindow() => EditorWindow.GetWindow<GestureHostWindow>("手势启动器");

    public static void Start()
    {
        var py = PythonExe;
        var dir = ScriptDir;
        if (!File.Exists(py))
        {
            Debug.LogWarning("[手势] Python 解释器不存在: " + py + " （Tools > 手势识别 > 启动器设置 里修改）");
            return;
        }
        if (!File.Exists(Path.Combine(dir, "main.py")))
        {
            Debug.LogWarning("[手势] 找不到 " + Path.Combine(dir, "main.py") + "，请检查程序目录设置");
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
            Debug.Log($"[手势] 已拉起手势宿主 (PID {proc?.Id}, 摄像头 {CamIndex}, 无窗口模式) —— 状态条见调试模式左下角");
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[手势] 启动失败: " + e.Message);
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
                pr.Kill();
                Debug.Log("[手势] 手势宿主进程已结束");
            }
        }
        catch { /* 进程已退出 */ }
        SessionState.SetInt(PidKey, -1);
    }

    sealed class GestureHostWindow : EditorWindow
    {
        string py, dir;
        int cam;
        bool auto;

        void OnEnable()
        {
            py = EditorPrefs.GetString(PyKey, @"D:\anaconda\envs\3DTracker\pythonw.exe");
            dir = EditorPrefs.GetString(DirKey, DefaultScriptDir);
            cam = EditorPrefs.GetInt(CamKey, 1);
            auto = EditorPrefs.GetBool(AutoKey, true);
        }

        void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "进入 Play 时自动以无窗口模式拉起手势识别程序（MediaPipe，摄像头识别手势后发 UDP→9755），" +
                "退出 Play 自动结束。默认摄像头 1（避开眼动仪的 0）。" +
                "首次使用先装依赖：在所用 Python 环境里 pip install -r Tools/Gesture/requirements.txt。" +
                "链路自检：python Tools/Gesture/send_test_packets.py。",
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
            if (GUILayout.Button("扫描可用摄像头")) { Save(); CameraScanUtility.ScanAndShow(py, "手势识别"); }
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
