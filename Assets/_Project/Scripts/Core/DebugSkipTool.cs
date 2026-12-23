#if UNITY_EDITOR
using System;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// 调试跳关通道（仅编辑器 Play 模式）：按 F1 进入调试模式后，F10 显隐面板。
/// 正式游玩（调试关闭）时本面板与 F10 均不生效。
/// - 场景直载：序章 / 神庙大厅 / 面具试炼 / 太阳井 / 第三山谷，绕过前置关卡
/// - 关键点传送：按当前场景过滤显示；坐标取自各场景实测地面（BoxCollider 顶面）与脚本内
///   基准点（出生平台/面具祭台/石路起止/重生点/出口凹室/飞行圆台等），WarpTo 会把"相机"
///   对齐到目标点（补偿头部跟踪偏移），传送后落在地面上方约 0.1m 由重力自然落底
/// - 特殊传送：左/右青铜门内侧（动态取门位置）、石像关重生点
/// - 跳关直入太阳井时自动补发金杖并装手（正常流程金杖在 Temple_XR 取得后带过来，
///   场景直载会丢失；也可在"状态重置"区手动补发）
/// - 状态重置：石像关复位、全局任务进度清零、打印玩家当前坐标（便于补充传送点）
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
        public string scene;        // 只在同名活动场景里显示/生效，避免跨场景误传送
        public Vector3 position;
        public float yaw;
        public int platformIndex;   // >=0 时同步 ValleyFlight 的飞行平台进度（第三山谷）
    }

    [SerializeField, Tooltip("传送点预设（按 scene 过滤显示；坐标为 XR Origin 根的目标位置，WarpTo 会补偿头部偏移）")]
    private WarpPoint[] warpPoints = new WarpPoint[]
    {
        // —— 序章·考古洞穴（地面高度取自场景 BoxCollider 顶面实测）——
        new WarpPoint { label = "出生平台·台阶前",  scene = "Prologue_Cave",   position = new Vector3(0f, 0.20f, 1.6f),           yaw = 0f },
        new WarpPoint { label = "出口·青铜大门",    scene = "Prologue_Cave",   position = new Vector3(0f, -3.30f, 17.0f),         yaw = 0f },
        // —— 神庙大厅（Temple_XR）——
        new WarpPoint { label = "神树前",          scene = "Temple_XR",       position = new Vector3(0f, 0.15f, -5.5f),          yaw = 0f },
        new WarpPoint { label = "太阳神庙·正门前",  scene = "Temple_XR",       position = new Vector3(0f, 1.15f, -8.5f),          yaw = 180f },
        new WarpPoint { label = "太阳神庙·门内",    scene = "Temple_XR",       position = new Vector3(0f, 1.08f, -11.5f),         yaw = 180f },
        // —— 面具试炼（MaskTrial_L01）——
        new WarpPoint { label = "出生点·场地中央",   scene = "MaskTrial_L01",   position = new Vector3(0f, 0.05f, 0f),             yaw = 0f },
        new WarpPoint { label = "面具祭台",        scene = "MaskTrial_L01",   position = new Vector3(-24.0f, -1.55f, -1.4f),     yaw = 270f },
        new WarpPoint { label = "石路·起点",       scene = "MaskTrial_L01",   position = new Vector3(-12.0f, 0.12f, 0f),         yaw = 90f },
        new WarpPoint { label = "石路·出口",       scene = "MaskTrial_L01",   position = new Vector3(11.5f, 0.10f, 0f),          yaw = 90f },
        new WarpPoint { label = "L03走廊·重生点",   scene = "MaskTrial_L01",   position = new Vector3(50.6f, 0.10f, 0f),          yaw = 90f },
        new WarpPoint { label = "L03石像阵",       scene = "MaskTrial_L01",   position = new Vector3(59.7f, 0.10f, -3.7f),       yaw = 90f },
        new WarpPoint { label = "L03出口凹室(触发通关)", scene = "MaskTrial_L01", position = new Vector3(82.8f, 0.10f, 1.2f),     yaw = 90f },
        // —— 太阳井（SolarWell）——
        new WarpPoint { label = "井底·出生点",     scene = "SolarWell",       position = new Vector3(-2.95f, -14.55f, -3.5f),    yaw = 180f },
        // —— 第三山谷（Sanxingdui_360）：ValleyFlight 序列化圆台坐标 +0.08（同 MoveSafely 惯例）——
        new WarpPoint { label = "起飞平台①",       scene = "Sanxingdui_360",  position = new Vector3(-10.75f, 15.61f, -63.82f),  yaw = 8f,  platformIndex = 0 },
        new WarpPoint { label = "圆台②",          scene = "Sanxingdui_360",  position = new Vector3(-9.24f, 18.79f, -53.14f),   yaw = 22f, platformIndex = 1 },
        new WarpPoint { label = "圆台③",          scene = "Sanxingdui_360",  position = new Vector3(-0.98f, 18.53f, -33.19f),   yaw = 41f, platformIndex = 2 },
        new WarpPoint { label = "圆台④",          scene = "Sanxingdui_360",  position = new Vector3(17.19f, 18.08f, -12.30f),   yaw = 45f, platformIndex = 3 },
        new WarpPoint { label = "末平台·返程点",    scene = "Sanxingdui_360",  position = new Vector3(38.00f, 19.41f, 8.14f),     yaw = 45f, platformIndex = 4 },
        new WarpPoint { label = "神鸟祭台·通关点",  scene = "Sanxingdui_360",  position = new Vector3(53.5f, 23.05f, 27.6f),      yaw = 0f,  platformIndex = 4 },
    };

    private static bool showPanel;   // static：跨场景保留面板开关状态
    private static bool pendingStaffEquip;   // 跳关直入太阳井时，加载完成后补发金杖
    private Vector2 sceneScroll;

    private static readonly (string label, string scene)[] Scenes =
    {
        ("序章", "Prologue_Cave"),
        ("神庙大厅", "Temple_XR"),
        ("面具试炼", "MaskTrial_L01"),
        ("太阳井", "SolarWell"),
        ("第三山谷", "Sanxingdui_360"),
    };

    internal static void Attach()
    {
        var scene = SceneManager.GetActiveScene();
        XROrigin origin = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            origin = root.GetComponentInChildren<XROrigin>(true);
            if (origin != null) break;
        }
        var target = origin != null && origin.Camera != null ? origin.Camera : Camera.main;
        if (target == null) return;
        var existing = FindFirstObjectByType<DebugSkipTool>();
        if (existing != null)
        {
            if (existing.transform == target.transform) return;
            Destroy(existing); // 残留在旧场景相机上，主动转移
        }
        target.gameObject.AddComponent<DebugSkipTool>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        Attach();
        SceneManager.sceneLoaded += OnSceneLoaded;
        SceneManager.activeSceneChanged += (_, _) => Attach();
        Debug.Log("[跳关] 调试面板就绪：F10 显隐（仅编辑器）");
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        Attach();
        // 粉紫排查：打印实际生效的管线资产（档位覆盖优先于全局默认）
        var level = QualitySettings.renderPipeline;
        var global = GraphicsSettings.defaultRenderPipeline;
        Debug.Log($"[管线] 已加载 {scene.name} —— 档位覆盖={(level != null ? level.name : "(无，用全局)")} " +
                  $"全局默认={(global != null ? global.name : "(无)")}");
        if (pendingStaffEquip && scene.name == "SolarWell")
        {
            pendingStaffEquip = false;
            CampaignTool.DebugEnsureEquippedStaff();
        }
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null && DebugMode.Enabled && kb.f10Key.wasPressedThisFrame) showPanel = !showPanel;
    }

    private void OnGUI()
    {
        if (!showPanel || !DebugMode.Enabled) return;
        var rect = new Rect(12f, 96f, 330f, 500f);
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
        string activeScene = SceneManager.GetActiveScene().name;
        var wps = System.Array.FindAll(warpPoints, w => w.scene == activeScene);
        GUILayout.Label($"② 本场景传送点（{activeScene}，共 {wps.Length} 个）");
        if (wps.Length == 0)
            GUILayout.Label("（当前场景没有预设传送点，其他场景的点不会误传送）");
        for (int i = 0; i < wps.Length; i++)
        {
            if (GUILayout.Button("传送 → " + wps[i].label, GUILayout.Height(22f)))
                WarpTo(wps[i]);
        }

        GUILayout.Space(8f);
        GUILayout.Label("③ 特殊传送");
        if (GUILayout.Button("传送 → 左门·纵目试炼门内侧", GUILayout.Height(22f))) WarpTempleGate();
        if (GUILayout.Button("传送 → 右门·神鸟谷门内侧", GUILayout.Height(22f))) WarpValleyGate();
        if (GUILayout.Button("传送 → 石像关重生点", GUILayout.Height(22f))) WarpGuardianRespawn();

        GUILayout.Space(8f);
        GUILayout.Label("④ 状态重置 / 测试辅助");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("石像关重置", GUILayout.Height(22f))) ResetGuardians();
        if (GUILayout.Button("设置已通关", GUILayout.Height(22f)))
        {
            var mgr = GuardianManager.Instance;
            if (mgr == null) Debug.LogWarning("[跳关] 本场景没有 GuardianManager（先进入面具试炼场景）");
            else mgr.DebugForceReady();
        }
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("进度清零", GUILayout.Height(22f))) { GameProgress.Reset(); Debug.Log("[跳关] GameProgress 已清零"); }
        if (GUILayout.Button("打印坐标", GUILayout.Height(22f))) LogPlayerPosition();
        if (GUILayout.Button("补发金杖", GUILayout.Height(22f))) CampaignTool.DebugEnsureEquippedStaff();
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
        if (scene == "SolarWell") pendingStaffEquip = true;
        SceneManager.LoadScene(scene);
    }

    static void WarpTo(WarpPoint p) => WarpTo(p.position, p.yaw, p.platformIndex);

    static void WarpTo(Vector3 pos, float yaw, int platformIndex = -1)
    {
        var origin = FindFirstObjectByType<XROrigin>();
        if (origin == null) { Debug.LogWarning("[跳关] 场景里没有 XR Origin"); return; }
        var rootT = origin.Origin.transform;
        var cc = rootT.GetComponent<CharacterController>();
        // 对齐"相机"而不是 rig 原点：把头部跟踪偏移一并补偿，否则人会偏离目标点半米
        Vector3 headLocal = Vector3.zero;
        if (origin.Camera != null)
            headLocal = rootT.InverseTransformPoint(origin.Camera.transform.position);
        var yawRot = Quaternion.Euler(0f, yaw, 0f);
        Vector3 headXZ = yawRot * new Vector3(headLocal.x, 0f, headLocal.z);
        if (cc != null) cc.enabled = false;
        rootT.position = pos - headXZ;
        rootT.rotation = yawRot;
        if (cc != null) cc.enabled = true;
        if (platformIndex >= 0)
        {
            var flight = FindFirstObjectByType<ValleyFlight>();
            if (flight != null) flight.DebugSetPlatform(platformIndex);
        }
        // 在太阳井内任意传送都顺手补杖：已持有则无操作，没有则生成并装手
        if (SceneManager.GetActiveScene().name == "SolarWell")
            CampaignTool.DebugEnsureEquippedStaff();
        Debug.Log("[跳关] 已传送到 " + pos + " 朝向 " + yaw + "°");
    }

    // 与 EntryKeyboardCheck 同款落位：青铜门内侧（MaskGateEntrance 神庙一侧前方）
    static void WarpTempleGate()
    {
        var entrance = FindFirstObjectByType<MaskGateEntrance>();
        if (entrance == null) { Debug.LogWarning("[跳关] 本场景没有 MaskGateEntrance（请先进入神庙场景）"); return; }
        WarpTo(entrance.transform.TransformPoint(new Vector3(0f, 0.055f, -0.76f)), entrance.transform.eulerAngles.y);
    }

    // 右门（神鸟谷）同理：门枢神庙一侧前方一点
    static void WarpValleyGate()
    {
        var gate = FindFirstObjectByType<ValleyGate>();
        if (gate == null) { Debug.LogWarning("[跳关] 本场景没有 ValleyGate（请先进入神庙场景）"); return; }
        WarpTo(gate.transform.TransformPoint(new Vector3(0f, 0.055f, -0.76f)), gate.transform.eulerAngles.y);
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
        if (origin == null || origin.Camera == null) return;
        var t = origin.Origin.transform;
        float camYaw = origin.Camera.transform.eulerAngles.y;
        Debug.Log($"[跳关] 脚底位置 ({t.position.x:F2}, {t.position.y:F2}, {t.position.z:F2}) 视线朝向 {camYaw:F0}°" +
                  " —— 粘进 DebugSkipTool.warpPoints 时填入 position，yaw 填视线朝向");
    }
}
#endif
