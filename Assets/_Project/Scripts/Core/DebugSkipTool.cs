#if UNITY_EDITOR
using System;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// 调试跳关通道（仅编辑器 Play 模式）：按 F1 进入调试模式后，F10 显隐面板。
/// 正式游玩（调试关闭）时本面板与 F10 均不生效。
/// - 场景直载：序章 / 神庙大厅 / 面具试炼，绕过前置关卡
/// - 关键点传送：视路起点 / L02 拼图 / L03 走廊 / L03 石像阵 / L03 出口（可在 Inspector 增改）
/// - 状态重置：石像关机会与石像复位、全局任务进度清零、打印玩家当前坐标（便于补充传送点）
/// 与既有快捷键的分工：F2 立体/单相机切换(StereoSBS/CaveStereoRig)、F5/F9 出生点工具(SpawnPointTool)、
/// F6-F8/F12 IMU、F11 眼动落点。
/// </summary>
[DefaultExecutionOrder(-80)]
public sealed class DebugSkipTool : MonoBehaviour
{
    [Serializable]
    public struct WarpPoint
    {
        public string label;
        public Vector3 position;
        public float yaw;
    }

    [SerializeField, Tooltip("传送点预设（面具试炼场景内坐标，按实测可增改）")]
    private WarpPoint[] warpPoints = new WarpPoint[]
    {
        new WarpPoint { label = "视路起点",   position = new Vector3(-13.0f, 0.10f, 0.0f),  yaw = 90f },
        new WarpPoint { label = "L02 拼图",   position = new Vector3(31.5f, 0.10f, 0.0f),   yaw = 90f },
        new WarpPoint { label = "L03 走廊",   position = new Vector3(50.6f, 0.10f, 0.0f),   yaw = 90f },
        new WarpPoint { label = "L03 石像阵", position = new Vector3(59.7f, 0.10f, -3.7f),  yaw = 90f },
        new WarpPoint { label = "L03 出口",   position = new Vector3(82.0f, 0.10f, 1.2f),   yaw = 90f },
    };

    private bool showPanel;
    private Vector2 sceneScroll;

    private static readonly (string label, string scene)[] Scenes =
    {
        ("序章·考古现场", "Prologue_Cave"),
        ("神庙大厅", "Temple_XR"),
        ("面具试炼", "MaskTrial_L01"),
    };

    internal static void Attach()
    {
        if (FindFirstObjectByType<DebugSkipTool>() != null) return;
        var origin = FindFirstObjectByType<XROrigin>();
        var target = origin != null && origin.Camera != null ? origin.Camera : Camera.main;
        if (target == null) return;
        target.gameObject.AddComponent<DebugSkipTool>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        Attach();
        SceneManager.sceneLoaded += (_, _) => Attach();
        Debug.Log("[跳关] 调试面板就绪：F10 显隐（仅编辑器）");
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null && DebugMode.Enabled && kb.f10Key.wasPressedThisFrame) showPanel = !showPanel;
    }

    private void OnGUI()
    {
        if (!showPanel || !DebugMode.Enabled) return;
        var rect = new Rect(12f, 96f, 330f, 430f);
        GUI.Box(rect, "调试跳关 (F10)");
        GUILayout.BeginArea(new Rect(rect.x + 8f, rect.y + 22f, rect.width - 16f, rect.height - 30f));

        GUILayout.Label("① 直达场景");
        GUILayout.BeginHorizontal();
        foreach (var (label, scene) in Scenes)
        {
            if (GUILayout.Button(label, GUILayout.Height(24f))) LoadScene(scene);
        }
        GUILayout.EndHorizontal();

        GUILayout.Space(8f);
        GUILayout.Label("② 面具试炼·传送点");
        var wps = warpPoints;
        for (int i = 0; i < wps.Length; i++)
        {
            if (GUILayout.Button("传送 → " + wps[i].label, GUILayout.Height(22f)))
                WarpTo(wps[i].position, wps[i].yaw);
        }

        GUILayout.Space(8f);
        GUILayout.Label("③ 特殊传送");
        if (GUILayout.Button("传送 → 神庙·青铜门内侧", GUILayout.Height(22f))) WarpTempleGate();
        if (GUILayout.Button("传送 → 石像关重生点", GUILayout.Height(22f))) WarpGuardianRespawn();

        GUILayout.Space(8f);
        GUILayout.Label("④ 状态重置");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("石像关重置", GUILayout.Height(22f))) ResetGuardians();
        if (GUILayout.Button("进度清零", GUILayout.Height(22f))) { GameProgress.Reset(); Debug.Log("[跳关] GameProgress 已清零"); }
        if (GUILayout.Button("打印坐标", GUILayout.Height(22f))) LogPlayerPosition();
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);
        var origin = FindFirstObjectByType<XROrigin>();
        if (origin != null)
            GUILayout.Label("玩家位置: " + origin.Origin.transform.position.ToString("F1"));

        GUILayout.EndArea();
    }

    static void LoadScene(string scene)
    {
        Debug.Log("[跳关] 加载场景 " + scene);
        SceneManager.LoadScene(scene);
    }

    static void WarpTo(Vector3 pos, float yaw)
    {
        var origin = FindFirstObjectByType<XROrigin>();
        if (origin == null) { Debug.LogWarning("[跳关] 场景里没有 XR Origin"); return; }
        var root = origin.Origin.transform.gameObject;
        var cc = root.GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;
        root.transform.position = pos;
        root.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        if (cc != null) cc.enabled = true;
        Debug.Log("[跳关] 已传送到 " + pos + " 朝向 " + yaw + "°");
    }

    // 与 EntryKeyboardCheck 同款落位：青铜门内侧（MaskGateEntrance 前方一点）
    static void WarpTempleGate()
    {
        var entrance = FindFirstObjectByType<MaskGateEntrance>();
        if (entrance == null) { Debug.LogWarning("[跳关] 本场景没有 MaskGateEntrance（请先进入神庙场景）"); return; }
        WarpTo(entrance.transform.TransformPoint(new Vector3(0f, 0.055f, -0.76f)), entrance.transform.eulerAngles.y);
    }

    static void WarpGuardianRespawn()
    {
        var mgr = GuardianManager.Instance;
        if (mgr == null) { Debug.LogWarning("[跳关] 本场景没有 GuardianManager"); return; }
        // 借 DebugReset 的传送逻辑回到走廊
        mgr.DebugReset();
    }

    static void ResetGuardians()
    {
        if (GuardianManager.Instance == null) { Debug.LogWarning("[跳关] 本场景没有 GuardianManager"); return; }
        GuardianManager.Instance.DebugReset();
    }

    static void LogPlayerPosition()
    {
        var origin = FindFirstObjectByType<XROrigin>();
        if (origin == null) return;
        var t = origin.Origin.transform;
        Debug.Log($"[跳关] 当前位置 ({t.position.x:F2}, {t.position.y:F2}, {t.position.z:F2}) 朝向 {t.eulerAngles.y:F0}° —— 复制到 warpPoints 数组即可固化为传送点");
    }
}
#endif
