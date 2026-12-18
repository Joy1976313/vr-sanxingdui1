using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Gravity;

/// <summary>
/// 桌面键鼠模式（F4 切换，正式游玩与调试模式都可用）。每次 Play 默认关闭。开启后：
///   - 隐藏两只模拟手柄的 3D 模型（XRBaseController.hideControllerModel），画面干净
///   - 屏蔽 XR Device Simulator 的键盘位移，禁用 MaskTrialDesktopMovement，避免双重移动
///   - 移动由本组件接管：WASD 移动（相机朝向）、左Shift 冲刺、空格 跳跃（自带重力；
///     第三山谷除外——空格保留给"带神鸟飞行"）
///   - E 抓取/佩戴/推门：注视目标按 E——纵目面具直接佩戴；PushGate 推门（太阳神庙正门等）
///     直接自动推开；（CampaignTool 道具仍由其自身 E/F 响应）
///   - 鼠标视角仍由 XR Device Simulator 负责（本组件不动相机旋转）
/// 关闭时恢复以上全部状态；切场景（含附加加载换场）时若处于开启状态会自动在新场景重新接管。
/// </summary>
[DefaultExecutionOrder(400)]
public sealed class DesktopControls : MonoBehaviour
{
    public const float WalkSpeed = 3.2f;
    public const float SprintMultiplier = 1.8f;
    public const float JumpSpeed = 4.6f;
    public const float GravityAcceleration = -14f;
    public const float GrabRange = 3f;

    public static bool Active { get; private set; }

    float verticalVelocity;
    float savedSimTranslate = 5f;
    bool simSaved;
    GameObject savedSimRef;
    MaskTrialDesktopMovement savedMtm;
    bool savedMtmEnabled;
    GravityProvider savedGravity;
    bool savedGravityEnabled;
    readonly System.Collections.Generic.List<(XRBaseController c, bool hidden)> savedControllers = new();
    readonly System.Collections.Generic.List<(Renderer r, bool on)> savedRenderers = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var go = new GameObject("DesktopControls");
        DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideAndDontSave;
        go.AddComponent<DesktopControls>();
        SceneManager.sceneLoaded += (_, _) => { if (Active) FindFirstObjectByType<DesktopControls>()?.TakeOver(); };
        SceneManager.activeSceneChanged += (_, _) => { if (Active) FindFirstObjectByType<DesktopControls>()?.TakeOver(); };
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.f4Key.wasPressedThisFrame) SetActive(!Active);
        if (Active)
        {
            DriveMovement(kb);
            HandleGrab(kb);
        }
    }

    void SetActive(bool on)
    {
        if (Active == on) return;
        Active = on;
        if (on) TakeOver();
        else Restore();
        Debug.Log(on
            ? "[桌面控制] 已开启：WASD 移动 / 左Shift 冲刺 / 空格 跳跃 / E 抓取佩戴；模拟手柄已隐藏，鼠标视角不变"
            : "[桌面控制] 已关闭：恢复 XR 模拟器手柄与原有移动方式");
    }

    void TakeOver()
    {
        ResetSceneState();

        // 1) 模拟器：屏蔽其键盘位移（鼠标视角保留）。Include 兼顾休眠物体（第三山谷预载）
        var sim = FindFirstObjectByType<XRDeviceSimulator>(FindObjectsInactive.Include);
        if (sim != null)
        {
            savedSimRef = sim.gameObject;
            savedSimTranslate = sim.keyboardBodyTranslateMultiplier;
            simSaved = true;
            sim.keyboardBodyTranslateMultiplier = 0f;
        }

        // 2) 隐藏两只模拟手柄：hideControllerModel + 关掉手柄物体下全部可见组件
        //    （模型网格、交互射线 LineRenderer、指尖白点等全在这棵子树下）
        savedControllers.Clear();
        savedRenderers.Clear();
        foreach (var c in FindObjectsByType<XRBaseController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            savedControllers.Add((c, c.hideControllerModel));
            c.hideControllerModel = true;
            foreach (var r in c.GetComponentsInChildren<Renderer>(true))
            {
                savedRenderers.Add((r, r.enabled));
                r.enabled = false;
            }
        }

        // 3) 面具试炼自带桌面移动：暂停，避免双重 WASD
        savedMtm = FindFirstObjectByType<MaskTrialDesktopMovement>(FindObjectsInactive.Include);
        if (savedMtm != null) { savedMtmEnabled = savedMtm.enabled; savedMtm.enabled = false; }

        // 4) XRI 重力provider：桌面模式下由本组件接管重力与跳跃
        savedGravity = FindFirstObjectByType<GravityProvider>(FindObjectsInactive.Include);
        if (savedGravity != null) { savedGravityEnabled = savedGravity.enabled; savedGravity.enabled = false; }
        verticalVelocity = 0f;
    }

    void Restore()
    {
        if (simSaved && savedSimRef != null)
        {
            var sim = savedSimRef.GetComponent<XRDeviceSimulator>();
            if (sim != null) sim.keyboardBodyTranslateMultiplier = savedSimTranslate;
        }
        simSaved = false;
        foreach (var (c, hidden) in savedControllers)
            if (c != null) c.hideControllerModel = hidden;
        foreach (var (r, on) in savedRenderers)
            if (r != null) r.enabled = on;
        savedControllers.Clear();
        savedRenderers.Clear();
        if (savedMtm != null) savedMtm.enabled = savedMtmEnabled;
        if (savedGravity != null) savedGravity.enabled = savedGravityEnabled;
        savedMtm = null;
        savedGravity = null;
        savedSimRef = null;
    }

    void ResetSceneState()
    {
        // 切场景后旧引用已销毁（Unity 假 null），只保留仍有效的恢复逻辑
        if (simSaved && savedSimRef == null) simSaved = false;
        foreach (var (c, hidden) in savedControllers)
            if (c == null) { savedControllers.Clear(); break; }
        if (savedMtm == null) savedMtmEnabled = false;
        if (savedGravity == null) savedGravityEnabled = false;
    }

    void DriveMovement(Keyboard kb)
    {
        var origin = FindFirstObjectByType<XROrigin>();
        if (origin == null || origin.Camera == null) return;
        var rootT = origin.Origin.transform;

        Vector2 wasd = Vector2.zero;
        if (kb.wKey.isPressed) wasd.y += 1f;
        if (kb.sKey.isPressed) wasd.y -= 1f;
        if (kb.aKey.isPressed) wasd.x -= 1f;
        if (kb.dKey.isPressed) wasd.x += 1f;

        float speed = WalkSpeed * (kb.leftShiftKey.isPressed ? SprintMultiplier : 1f);
        var cam = origin.Camera.transform;
        Vector3 fwd = cam.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        fwd.Normalize();
        Vector3 right = cam.right; right.y = 0f; right.Normalize();
        Vector3 move = (fwd * wasd.y + right * wasd.x);
        if (move.sqrMagnitude > 1f) move.Normalize();
        move *= speed * Time.deltaTime;

        var cc = rootT.GetComponent<CharacterController>();
        if (cc != null && cc.enabled)
        {
            // 垂直方向由本组件负责（GravityProvider 已暂停）：落地吸附 + 空格跳跃
            if (cc.isGrounded && verticalVelocity < 0f) verticalVelocity = -1.5f;
            verticalVelocity += GravityAcceleration * Time.deltaTime;
            if (kb.spaceKey.wasPressedThisFrame && cc.isGrounded &&
                FindFirstObjectByType<ValleyFlight>() == null)   // 第三山谷：空格留给神鸟飞行
            {
                verticalVelocity = JumpSpeed;
                Debug.Log("[桌面控制] 空格：跳跃");
            }
            cc.Move(move + Vector3.up * (verticalVelocity * Time.deltaTime));
        }
        else
        {
            rootT.position += move;   // 无 CharacterController 的场景：仅水平平移，无重力
        }
    }

    void HandleGrab(Keyboard kb)
    {
        if (!kb.eKey.wasPressedThisFrame) return;
        var origin = FindFirstObjectByType<XROrigin>();
        if (origin == null || origin.Camera == null) return;
        var cam = origin.Camera.transform;
        if (!Physics.Raycast(cam.position, cam.forward, out var hit, GrabRange,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return;

        var mask = hit.collider.GetComponentInParent<GoldenMaskWearable>();
        if (mask != null && !mask.IsEquipped)
        {
            mask.DesktopEquip();
            Debug.Log("[桌面控制] E：已佩戴纵目面具");
            return;
        }
        var gate = hit.collider.GetComponentInParent<PushGate>();
        if (gate != null)
        {
            gate.OpenAutomatically(gate.OpenTarget);   // 按门自身配置的开幅自动推开
            Debug.Log("[桌面控制] E：已推开门 " + hit.collider.name);
            return;
        }
        Debug.Log("[桌面控制] E：注视目标 " + hit.collider.name +
                  "（金杖/神鸟/日晷碎片等道具请用 CampaignTool 的 E 拾取、F 使用）");
    }
}
