using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// 枚举本机可用摄像头编号：借目标 Python 环境（需装有 opencv-python）扫描 0~5 号，
/// 供眼动/手势启动器的设置窗口选用（"扫描可用摄像头"按钮）。
/// </summary>
public static class CameraScanUtility
{
    const string ScanScript = @"import cv2
found = []
for i in range(6):
    cap = cv2.VideoCapture(i, cv2.CAP_DSHOW)
    if cap.isOpened():
        found.append(str(i))
    cap.release()
print(' '.join(found) if found else '(none)')
";

    /// <summary>用指定 Python（pythonw 自动换 python 以便读输出）扫描摄像头，返回编号列表或错误说明。</summary>
    public static string Scan(string pythonExe)
    {
        var console = pythonExe.Replace("pythonw.exe", "python.exe");
        if (!File.Exists(console)) console = pythonExe;

        var script = Path.Combine(Path.GetTempPath(), "sanxingdui_cam_scan.py");
        File.WriteAllText(script, ScanScript);

        var psi = new ProcessStartInfo
        {
            FileName = console,
            Arguments = $"\"{script}\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        try
        {
            using var proc = Process.Start(psi);
            string output = proc.StandardOutput.ReadToEnd();
            string err = proc.StandardError.ReadToEnd();
            proc.WaitForExit(20000);
            if (!string.IsNullOrWhiteSpace(err) && string.IsNullOrWhiteSpace(output))
                return "扫描失败：" + err.Trim().Split('\n')[0];
            return string.IsNullOrWhiteSpace(output) ? "(none)" : output.Trim();
        }
        catch (System.Exception e)
        {
            return "无法启动 Python：" + e.Message;
        }
        finally
        {
            try { File.Delete(script); } catch { /* 临时文件清理失败可忽略 */ }
        }
    }

    /// <summary>扫描并弹窗展示结果（python 路径取自传入字符串）。</summary>
    public static void ScanAndShow(string pythonExe, string purpose)
    {
        string result = Scan(pythonExe);
        string msg = string.IsNullOrEmpty(result) || result == "(none)"
            ? "未找到可用摄像头 —— 请检查设备连接，以及该 Python 环境是否装了 opencv-python"
            : $"可用摄像头编号：{result}\n\n填入上方\"摄像头编号\"字段即可。";
        EditorUtility.DisplayDialog("摄像头扫描（" + purpose + "）", msg, "好");
        Debug.Log($"[摄像头扫描/{purpose}] 结果：{result}");
    }
}
