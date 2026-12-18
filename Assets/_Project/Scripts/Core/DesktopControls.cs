using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Gravity;

/// <summary>
/// 桌面键鼠模式（F4 切换，正式游玩与调试模式都可用）。每次 Play 默认关闭。
/// 开启 = 彻底放弃本场景自带的 XR 模拟：
///   - XR Device Simulator 整体停用（屏幕手柄、底部横幅、其自建 EventSystem 一并消失）
///   - 左右手柄整棵物体停用（模型/射线/白点/交互器全没了，画面彻底干净）
///   - 相机上的 TrackedPoseDriver 停用，鼠标视角改由本组件驱动（Esc 释放鼠标，点击画面重新锁定）
///   - 移动：WASD（相机朝向）、左Shift 冲刺、空格 跳跃（自带重力；第三山谷除外——空格留给神鸟飞行）
///   - E 交互：注视 3m 内目标按 E——纵目面具直接佩戴；PushGate 门（太阳神庙正门等）自动推开
///   - IMU 头追若在真正驱动相机（IsDrivingPose），鼠标视角自动避让
/// 关闭 = 恢复以上全部；切场景（含附加加载换场）时开启状态自动在新场景重新接管。
/// </summary>
[DefaultExecutionOrder(400)]
public sealed class DesktopControls : MonoBehaviour
{
    public const float WalkSpeed = 3.2f;
    public const float SprintMultiplier = 1.8f;
    public const float JumpSpeed = 4.6f;
    public const float GravityAcceleration = -14f;
    public const float GrabRange = 3f;
    public const float LookSensitivity = 0.12f;

    public static bool Active { get; private set; }

    float verticalVelocity;
    bool savedSimActive;
    GameObject savedSimRef;
    readonly System.Collections.Generic.List<(GameObject go, bool active)> savedControllerGOs = new();
    readonly System.Collections.Generic.List<Behaviour> poseDrivers = new();
    readonly System.Collections.Generic.List<(Behaviour b, bool on)> savedPoseDrivers = new();
    MaskTrialDesktopMovement savedMtm;
    bool savedMtmEnabled;
    GravityProvider savedGravity;
    bool savedGravityEnabled;
    CursorLockMode savedCursorLock;
    bool savedCursorVisible;
    float lookYawBase, lookYaw, lookPitch;
    bool cursorFree;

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
        if (!Active) return;
        HandleCursor(kb);
        ApplyLook();
        DriveMovement(kb);
        HandleGrab(kb);
    }

    void SetActive(bool on)
    {
        if (Active == on) return;
        Active = on;
        if (on) TakeOver(); else Restore();
        Debug.Log(on
            ? "[桌面控制] 已开启：XR 模拟器整体停用，WASD 移动 / 左Shift 冲刺 / 空格 跳跃 / E 抓取·推门 / 鼠标视角（Esc 释放，点击锁定）"
            : "[桌面控制] 已关闭：恢复 XR 模拟器与原有交互方式");
    }

    void TakeOver()
    {
        ResetSceneState();

        // 1) 彻底停用 XR Device Simulator（UI / EventSystem / 输入模拟一并消失）
        var sim = FindFirstObjectByType<XRDeviceSimulator>(FindObjectsInactive.Include);
        if (sim != null)
        {
            savedSimRef = sim.gameObject;
            savedSimActive = savedSimRef.activeSelf;
            savedSimRef.SetActive(false);
        }

        // 2) 左右手柄整棵物体停用：模型、射线、交互器、自带 TPD 全部消失
        savedControllerGOs.Clear();
        foreach (var c in FindObjectsByType<XRBaseController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var go = c.gameObject;
            savedControllerGOs.Add((go, go.activeSelf));
            go.SetActive(false);
        }

        // 3) 相机上的 TrackedPoseDriver 停用（视角改由本组件驱动）
        savedPoseDrivers.Clear();
        CollectPoseDrivers();
        foreach (var b in poseDrivers)
        {
            savedPoseDrivers.Add((b, b.enabled));
            b.enabled = false;
        }

        // 4) XRI 重力 provider：桌面模式下由本组件接管重力与跳跃
        savedGravity = FindFirstObjectByType<GravityProvider>(FindObjectsInactive.Include);
        if (savedGravity != null) { savedGravityEnabled = savedGravity.enabled; savedGravity.enabled = false; }

        // 5) 面具试炼自带桌面移动：暂停，避免双重 WASD
        savedMtm = FindFirstObjectByType<MaskTrialDesktopMovement>(FindObjectsInactive.Include);
        if (savedMtm != null) { savedMtmEnabled = savedMtm.enabled; savedMtm.enabled = false; }

        // 6) 光标锁定 + 视角基准
        savedCursorLock = Cursor.lockState;
        savedCursorVisible = Cursor.visible;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        cursorFree = false;
        InitLook();
        verticalVelocity = 0f;
    }

    void Restore()
    {
        if (savedSimRef != null) savedSimRef.SetActive(savedSimActive);
        foreach (var (go, active) in savedControllerGOs)
            if (go != null) go.SetActive(active);
        foreach (var (b, on) in savedPoseDrivers)
            if (b != null) b.enabled = on;
        savedControllerGOs.Clear();
        savedPoseDrivers.Clear();
        poseDrivers.Clear();
        if (savedGravity != null) savedGravity.enabled = savedGravityEnabled;
        if (savedMtm != null) savedMtm.enabled = savedMtmEnabled;
        savedGravity = null;
        savedMtm = null;
        savedSimRef = null;
        Cursor.lockState = savedCursorLock;
        Cursor.visible = savedCursorVisible;
    }

    void ResetSceneState()
    {
        // 切场景后旧引用已销毁（Unity 假 null），清掉避免误恢复
        if (savedSimRef == null) savedSimActive = false;
        savedControllerGOs.RemoveAll(e => e.go == null);
        savedPoseDrivers.RemoveAll(e => e.b == null);
        poseDrivers.RemoveAll(b => b == null);
        if (savedMtm == null) savedMtmEnabled = false;
        if (savedGravity == null) savedGravityEnabled = false;
    }

    // 相机到 XR Origin 根之间的 TrackedPoseDriver（与 ImuHeadTracking 的查找口径一致）
    void CollectPoseDrivers()
    {
        poseDrivers.Clear();
        var origin = FindFirstObjectByType<XROrigin>(FindObjectsInactive.Include);
        var cam = origin != null && origin.Camera != null ? origin.Camera : Camera.main;
        if (cam == null) return;
        for (var t = cam.transform; t != null && t.GetComponent<XROrigin>() == null; t = t.parent)
            foreach (var b in t.GetComponents<Behaviour>())
                if (b != null && b.GetType().Name == "TrackedPoseDriver")
                    poseDrivers.Add(b);
    }

    void InitLook()
    {
        var origin = FindFirstObjectByType<XROrigin>(FindObjectsInactive.Include);
        var cam = origin != null && origin.Camera != null ? origin.Camera : Camera.main;
        if (cam == null) { lookYawBase = 0f; lookYaw = 0f; lookPitch = 0f; return; }
        var e = cam.transform.localEulerAngles;
        lookYawBase = e.y;
        lookPitch = e.x > 180f ? e.x - 360f : e.x;
        lookYaw = 0f;
    }

    void HandleCursor(Keyboard kb)
    {
        if (kb.escapeKey.wasPressedThisFrame && !cursorFree)
        {
            cursorFree = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
        else if (cursorFree && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
        {
            cursorFree = false;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    void ApplyLook()
    {
        var origin = FindFirstObjectByType<XROrigin>();
        if (origin == null || origin.Camera == null) return;
        var cam = origin.Camera.transform;

        var imu = FindFirstObjectByType<ImuHeadTracking>();
        bool imuDrives = imu != null && imu.IsDrivingPose;
        if (imuDrives) return;   // IMU 正在驱动相机时鼠标视角避让

        // IMU 暂停/释放时可能把 TrackedPoseDriver 重新打开，保持压制
        foreach (var b in poseDrivers)
            if (b != null && b.enabled) b.enabled = false;

        var mouse = Mouse.current;
        if (mouse != null && !cursorFree)
        {
            var d = mouse.delta.ReadValue() * LookSensitivity;
            lookYaw += d.x;
            lookPitch = Mathf.Clamp(lookPitch - d.y, -85f, 85f);
        }
        cam.localRotation = Quaternion.Euler(lookPitch, lookYawBase + lookYaw, 0f);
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
        var wellExit = hit.collider.GetComponentInParent<SolarWellExit>();
        if (wellExit != null)
        {
            // 太阳井尽端门自带 PushGate，但传送/预加载全由 SolarWellExit.OpenAfterDrawing 驱动——
            // 直接推门只会开门扇、永远不换场景。走正规开门流程（要求日晷拼完 + 金杖在手）。
            wellExit.OpenAfterDrawing();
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
