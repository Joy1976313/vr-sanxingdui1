using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEditor;

/// <summary>
/// Play 模式快捷键工具（仅调试模式生效，按 F1 进入调试）：
/// - 按 F5：把玩家当前所处位置存为"该场景的偏好出生点"（写入 EditorPrefs，按场景名记录）
/// - 按 F9：立即把玩家传送到该场景的偏好出生点（快速校准预览）
/// 位置在停止 Play 后依然保留（编辑器级持久存储）。
/// 挂在 XR Origin 上即可（编辑态挂，Play 中生效）。
/// </summary>
[AddComponentMenu("三星堆/出生点调试工具")]
public class SpawnPointTool : MonoBehaviour
{
    private string Key => "SpawnPref_" + SceneManager.GetActiveScene().name;

    private void Update()
    {
        var kb = Keyboard.current;
        if (kb == null || !DebugMode.Enabled) return;   // 正式游玩不响应调试按键
        if (kb.f5Key.wasPressedThisFrame)
        {
            Vector3 p = transform.position;
            Vector3 e = transform.eulerAngles;
            EditorPrefs.SetFloat(Key + "_x", p.x);
            EditorPrefs.SetFloat(Key + "_y", p.y);
            EditorPrefs.SetFloat(Key + "_z", p.z);
            EditorPrefs.SetFloat(Key + "_ry", e.y);
            Debug.Log($"[出生点] {SceneManager.GetActiveScene().name} 已存: ({p.x:F2}, {p.y:F2}, {p.z:F2}) 朝向{e.y:F0}°  (F9 可快速传送回来)");
        }
        if (kb.f9Key.wasPressedThisFrame)
        {
            if (!EditorPrefs.HasKey(Key + "_x")) return;
            Vector3 p = new Vector3(
                EditorPrefs.GetFloat(Key + "_x"),
                EditorPrefs.GetFloat(Key + "_y"),
                EditorPrefs.GetFloat(Key + "_z"));
            float ry = EditorPrefs.GetFloat(Key + "_ry");
            var cc = GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            transform.position = p;
            transform.rotation = Quaternion.Euler(0, ry, 0);
            if (cc != null) cc.enabled = true;
            Debug.Log($"[出生点] 已传送到偏好点 ({p.x:F2}, {p.y:F2}, {p.z:F2})");
        }
    }

    /// <summary>停止 Play 后由你手动把偏好点写回场景（或用 Start() 自动应用）：</summary>
    private void Start()
    {
        // Play 开始时若有偏好点则应用（改这里可控制是否自动使用）
        if (EditorPrefs.HasKey(Key + "_x"))
        {
            Vector3 p = new Vector3(
                EditorPrefs.GetFloat(Key + "_x"),
                EditorPrefs.GetFloat(Key + "_y"),
                EditorPrefs.GetFloat(Key + "_z"));
            float ry = EditorPrefs.GetFloat(Key + "_ry");
            var cc = GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            transform.position = p;
            transform.rotation = Quaternion.Euler(0, ry, 0);
            if (cc != null) cc.enabled = true;
        }
    }
}
