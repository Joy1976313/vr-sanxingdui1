using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Gravity;
using Unity.VRTemplate;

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
    public const float StickSpeedScale = .75f;
    public const float WalkSpeed = 3.2f;
    public const float SprintMultiplier = 1.8f;
    public const float JumpSpeed = 4.6f;
    public const float GravityAcceleration = -14f;
    public const float GrabRange = 3f;
    public const float LookSensitivity = 0.12f;

    public static bool Active { get; private set; }

    float verticalVelocity;
    float jumpRequestUntil = float.NegativeInfinity;
    bool spaceWasHeld;
    bool savedSimActive;
    GameObject savedSimRef;
    readonly System.Collections.Generic.List<(GameObject go, bool active)> savedControllerGOs = new();
    readonly System.Collections.Generic.List<(GameObject go, bool active)> savedCallouts = new();
    readonly System.Collections.Generic.List<(Behaviour b, bool on)> savedCalloutBehaviours = new();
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
    float nextEventSystemPrune;
    float nextXrSelfHealCheck;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var go = new GameObject("DesktopControls");
        DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideAndDontSave;
        var dc = go.AddComponent<DesktopControls>();
        SceneManager.sceneLoaded += (scene, _) =>
        {
            if (scene != SceneManager.GetActiveScene()) return;
            FixCaveSpawn(scene);
            if (Active) FindFirstObjectByType<DesktopControls>()?.TakeOver();
        };
        SceneManager.activeSceneChanged += (_, to) =>
        {
            FixCaveSpawn(to);
            if (Active) FindFirstObjectByType<DesktopControls>()?.TakeOver();
        };
        // 首个场景（Play 启动场景）的 sceneLoaded 事件发生在本组件订阅之前——启动时补一次
        FixCaveSpawn(SceneManager.GetActiveScene());
        // 最终游戏 = 自制手柄 + 键鼠，Play 默认进入键盘控制模式（F4 可切回 XR 模拟器模式）
        dc.SetActive(true);
    }

    void Update()
    {
        // 重复 EventSystem 会每帧刷警告淹没控制台（序章自带一个 + XR 模拟器一个）——
        // 每 1 秒清理一次，只保留活动场景里那个，与 F4 开关无关
        if (Time.unscaledTime >= nextEventSystemPrune)
        {
            nextEventSystemPrune = Time.unscaledTime + 1f;
            PruneDuplicateEventSystems();
        }

        // 自愈：键盘模式下若场景里出现了"未停用的 XR 模拟器/手柄模型"（转场漏网、
        // 订阅链被打断等任何原因），1 秒内自动接管——现场演示不依赖事件时序
        if (Active && Time.unscaledTime >= nextXrSelfHealCheck)
        {
            nextXrSelfHealCheck = Time.unscaledTime + 1f;
            if (FindFirstObjectByType<XRDeviceSimulator>(FindObjectsInactive.Exclude) != null ||
                FindFirstObjectByType<XRBaseController>(FindObjectsInactive.Exclude) != null)
            {
                Debug.Log("[桌面控制] 检测到未停用的 XR 模拟器/手柄，重新接管");
                TakeOver();
            }
        }

        // 序章出生点保护窗（5 秒）：只纠正"明显低于出生点"（深度超 40cm，即真的在地板下）
        // 的情况——物理落地的高度微调（±几厘米）属正常站立，不干预，避免和重力对拉抖动
        if (caveFixWindowEnd > 0f)
        {
            if (Time.realtimeSinceStartup >= caveFixWindowEnd)
            {
                caveFixWindowEnd = 0f;
            }
            else if (SceneManager.GetActiveScene().name == "Prologue_Cave" &&
                     Time.unscaledTime - lastPlayerMove > 0.3f)
            {
                var originCaveFix = FindFirstObjectByType<XROrigin>();
                if (originCaveFix != null)
                {
                    var rootCaveFix = originCaveFix.Origin.transform;
                    if (rootCaveFix.position.y < CaveSpawnPoint.y - 0.4f)
                    {
                        Debug.LogWarning($"[桌面控制] 序章出生点陷入地面（{rootCaveFix.position:F2}），已拉回 {CaveSpawnPoint:F2}");
                        rootCaveFix.position = CaveSpawnPoint;
                    }
                }
            }
        }

        // 转场后 TakeOver 补跑：多播订阅链里若有组件抛异常，排在后面的订阅者会被跳过，
        // 导致新场景的模拟器/气泡漏禁用——限时重试兜底（现场演示时转场必须干净）
        if (Active && Time.realtimeSinceStartup < takeOverRetryUntil &&
            Time.unscaledTime - lastRetryAt > 0.5f)
        {
            lastRetryAt = Time.unscaledTime;
            FindFirstObjectByType<DesktopControls>()?.TakeOver();
        }

        var kb = Keyboard.current;
        if (kb?.f4Key.wasPressedThisFrame == true) SetActive(!Active);
        if (!Active) return;
        if (kb != null)
        {
            HandleCursor(kb);
            ApplyLook();
        }
        HandleGrab(kb);
        if (kb != null) DriveMovement(kb);
    }

    static void PruneDuplicateEventSystems()
    {
        var systems = FindObjectsByType<EventSystem>(FindObjectsSortMode.None);
        var activeScene = SceneManager.GetActiveScene();
        EventSystem keep = null;
        foreach (var es in systems)
        {
            if (!es.enabled) continue;
            if (keep == null && es.gameObject.scene == activeScene) { keep = es; break; }
        }
        if (keep == null)
        {
            foreach (var es in systems)
                if (es.enabled) { keep = es; break; }
        }
        if (keep == null) return;
        foreach (var es in systems)
        {
            if (es == keep || !es.enabled) continue;
            es.enabled = false;
            Debug.Log("[桌面控制] 已停用重复的 EventSystem '" + es.name + "'（消除刷屏警告）");
        }
    }

    // 序章洞穴：玩家 rig 的默认出生位（世界原点）在岩石凹槽内、入口地板标高之下，
    // 开局是"卡在石头里往下坠"。加载后无条件修正到入口地板（台阶前），
    // 并开 5 秒保护窗：期间若有系统把 rig 拉回低处会立即纠正并记录（用于查明元凶）。
    static readonly Vector3 CaveSpawnPoint = new Vector3(0f, 0f, 1.6f);   // 入口地板顶面 Y=0，站立时重力正好落在这里
    static float caveFixWindowEnd;
    static float lastPlayerMove;
    static float takeOverRetryUntil;
    static float lastRetryAt;

    static void FixCaveSpawn(Scene scene)
    {
        if (scene.name != "Prologue_Cave") return;
        caveFixWindowEnd = Time.realtimeSinceStartup + 5f;
        ApplyCaveSpawnFix(true);
    }

    static void ApplyCaveSpawnFix(bool logAlways)
    {
        var origin = FindFirstObjectByType<XROrigin>();
        if (origin == null) return;
        var root = origin.Origin.transform;
        if (logAlways)
            Debug.Log($"[桌面控制] 序章出生修正: {root.position:F2} → {CaveSpawnPoint:F2}");
        root.position = CaveSpawnPoint;
    }

    // 序章洞穴：出口青铜门是物理铰链门（刚体 + HingeJoint + XRGrabInteractable），
    // 无需补挂任何组件：普通模式抓着门扇甩开，桌面模式长按 E 渐开 / 点按轻推（见 HandleGrab）。
    // —— 推门手感参数 ——
    const float DoorPushAcceleration = 0.6f;    // 长按：加速度模式（与门质量无关），抵着门约 1 秒开满
    const float DoorTapImpulse = 0.03f;        // 点按：单次轻推（旧版 5，导致门被撞飞）
    const float DoorMaxAngularSpeed = 1f;   // 门角速度上限 rad/s（≈103°/s），超限不再加力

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

        // 2b) 手柄按键提示气泡（VRTemplate 的 Affordance Callouts，挂在相机偏移一侧，
        //     停用手柄不会带走它们）。注意只 SetActive 不够——CalloutGazeController 会在
        //     气泡进入视野时用 UnityEvent 把它重新点亮，必须连驱动组件一起禁用。
        //     全场景范围扫描（不只 rig 下），并记录命中数量便于排查。
        savedCallouts.Clear();
        savedCalloutBehaviours.Clear();
        int hiddenCallouts = 0;
        foreach (var sceneRoot in SceneManager.GetActiveScene().GetRootGameObjects())
        {
            foreach (var t in sceneRoot.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.Contains("Callout")) continue;
                savedCallouts.Add((t.gameObject, t.gameObject.activeSelf));
                t.gameObject.SetActive(false);
                foreach (var b in t.GetComponentsInChildren<Behaviour>(true))
                {
                    savedCalloutBehaviours.Add((b, b.enabled));
                    b.enabled = false;
                }
                hiddenCallouts++;
            }
        }
        Debug.Log($"[桌面控制] 已隐藏提示气泡 {hiddenCallouts} 组" +
                  (hiddenCallouts == 0 ? "（未找到 Callout 物体，见下方 Canvas 列表）" : ""));

        // 2c) VRTemplate 的气泡驱动器（CalloutGazeController 监视视线、进入视野就重新点亮
        //     气泡，且不在气泡子树下）——全局停用，恢复时再启用
        foreach (var c in FindObjectsByType<CalloutGazeController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            savedCalloutBehaviours.Add((c, c.enabled));
            c.enabled = false;
        }
        foreach (var c in FindObjectsByType<Callout>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            savedCalloutBehaviours.Add((c, c.enabled));
            c.enabled = false;
        }
        if (hiddenCallouts == 0)
        {
            foreach (var c in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Debug.Log("[桌面控制] 场景内 Canvas: '" + c.name + "' " +
                          (c.gameObject.activeInHierarchy ? "(激活)" : "(未激活)"));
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

        // 6) 光标锁定 + 视角基准；序章出生点再校正一次（曾有系统把 rig 挪回低处）
        if (SceneManager.GetActiveScene().name == "Prologue_Cave")
            ApplyCaveSpawnFix(true);
        savedCursorLock = Cursor.lockState;
        savedCursorVisible = Cursor.visible;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        cursorFree = false;
        InitLook();
        verticalVelocity = 0f;
        jumpRequestUntil = float.NegativeInfinity;
        // 2 秒内每 0.5 秒重跑一次 TakeOver：新场景里可能有延迟激活的物体需要补处理
        takeOverRetryUntil = Time.realtimeSinceStartup + 2f;
    }

    void Restore()
    {
        if (savedSimRef != null) savedSimRef.SetActive(savedSimActive);
        foreach (var (go, active) in savedControllerGOs)
            if (go != null) go.SetActive(active);
        foreach (var (go, active) in savedCallouts)
            if (go != null) go.SetActive(active);
        foreach (var (b, on) in savedCalloutBehaviours)
            if (b != null) b.enabled = on;
        foreach (var (b, on) in savedPoseDrivers)
            if (b != null) b.enabled = on;
        savedControllerGOs.Clear();
        savedCallouts.Clear();
        savedCalloutBehaviours.Clear();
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
        savedCallouts.RemoveAll(e => e.go == null);
        savedCalloutBehaviours.RemoveAll(e => e.b == null);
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
        bool spaceHeld = kb.spaceKey.isPressed;
        bool desktopJumpPressed = spaceHeld && !spaceWasHeld;
        spaceWasHeld = spaceHeld;

        // ValleyFlight owns the CharacterController while carrying the player.
        var valley = FindFirstObjectByType<ValleyFlight>();
        bool valleyIsActive = valley && valley.isActiveAndEnabled &&
            valley.gameObject.scene == SceneManager.GetActiveScene();
        if (valleyIsActive && valley.IsFlying)
        {
            verticalVelocity = 0f;
            return;
        }

        var origin = FindFirstObjectByType<XROrigin>();
        if (origin == null || origin.Camera == null) return;
        var rootT = origin.Origin.transform;

        Vector2 wasd = Vector2.zero;
        if (kb.wKey.isPressed) wasd.y += 1f;
        if (kb.sKey.isPressed) wasd.y -= 1f;
        if (kb.aKey.isPressed) wasd.x -= 1f;
        if (kb.dKey.isPressed) wasd.x += 1f;
        bool adjustingMirror = WellSlideInteraction.SuppressWandMovement;
        bool stickOnly = wasd == Vector2.zero && !adjustingMirror;
        if (!adjustingMirror) wasd += WandLink.MoveInput;
        if (wasd != Vector2.zero) lastPlayerMove = Time.unscaledTime;   // 玩家在主动走动

        float speed = WalkSpeed * ((kb.leftShiftKey.isPressed || (!adjustingMirror && WandLink.Sprint)) ? SprintMultiplier : 1f);
        var cam = origin.Camera.transform;
        Vector3 fwd = cam.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        fwd.Normalize();
        Vector3 right = cam.right; right.y = 0f; right.Normalize();
        Vector3 move = (fwd * wasd.y + right * wasd.x);
        float mag = move.magnitude;
        if (mag > 1f) { move.Normalize(); mag = 1f; }
        move *= speed * (stickOnly ? StickSpeedScale : 1f) * Mathf.Clamp01(mag) * Time.deltaTime;   // 摇杆轻推=慢走，推满=全速

        var cc = rootT.GetComponent<CharacterController>();
        if (cc != null && cc.enabled)
        {
            // 垂直方向由本组件负责（GravityProvider 已暂停）：落地吸附 + 空格跳跃
            if (!valleyIsActive && (desktopJumpPressed || WandLink.JumpPressed))
                jumpRequestUntil = Time.unscaledTime + .16f;

            bool wantsJump = !valleyIsActive && Time.unscaledTime <= jumpRequestUntil;
            bool grounded = cc.isGrounded;
            if (!grounded && wantsJump && verticalVelocity <= 0f)
                grounded = (cc.Move(Vector3.down * .065f) & CollisionFlags.Below) != 0;

            if (grounded && verticalVelocity < 0f) verticalVelocity = -1.5f;
            float gravityScale = valleyIsActive ? valley.GravityScale : 1f;
            verticalVelocity += GravityAcceleration * gravityScale * Time.deltaTime;
            if (wantsJump && grounded)
            {
                jumpRequestUntil = float.NegativeInfinity;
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

    static bool CastInteractionRay(Vector3 origin, Vector3 direction, out RaycastHit hit) =>
        Physics.Raycast(origin, direction, out hit, GrabRange, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

    static bool IsInteractionTarget(Collider target) =>
        target.GetComponentInParent<CampaignTool>() ||
        target.GetComponentInParent<PushGate>() ||
        target.GetComponentInParent<SolarWellExit>() ||
        target.GetComponentInParent<GoldenMaskWearable>() ||
        target.GetComponentInParent<HingeJoint>();

    void HandleGrab(Keyboard kb)
    {
        bool keyHeld = kb?.eKey.isPressed == true;
        bool keyPressed = kb?.eKey.wasPressedThisFrame == true;
        bool triggerHeld = WandLink.EHeld;
        bool triggerPressed = WandLink.EPressed;
        if (!keyHeld && !keyPressed && !triggerHeld && !triggerPressed) return;

        bool useTrigger = triggerPressed || (triggerHeld && !keyPressed && !keyHeld);
        bool interactHeld = useTrigger ? triggerHeld : keyHeld;
        bool interactPressed = useTrigger ? triggerPressed : keyPressed;
        var origin = FindFirstObjectByType<XROrigin>();
        if (origin == null || origin.Camera == null) return;
        if (useTrigger && interactPressed && CampaignTool.TryUsePuzzleTrigger(origin.Camera)) return;

        var cam = origin.Camera.transform;
        var aimDir = useTrigger && WandLink.AimValid ? WandLink.AimDirection : cam.forward;
        bool hitSomething = CastInteractionRay(cam.position, aimDir, out var hit);
        if (useTrigger && WandLink.AimValid && (!hitSomething || !IsInteractionTarget(hit.collider)) &&
            CastInteractionRay(cam.position, cam.forward, out var viewHit) && IsInteractionTarget(viewHit.collider))
        {
            aimDir = cam.forward;
            hit = viewHit;
            hitSomething = true;
        }

        if (useTrigger && interactPressed && DebugMode.Enabled)
            Debug.Log("[手柄] 收到按钮一按下：" + (hitSomething ? hit.collider.name : "三米内未命中物体"));
        if (!hitSomething) return;

        if (useTrigger && interactPressed && hit.collider.GetComponentInParent<CampaignTool>() is { } tool)
        {
            if (tool.TryPickUp(origin.Camera))
                Debug.Log("[手柄] 交互键：已拾取 " + tool.name);
            return;
        }

        // 物理铰链门（序章出口）优先处理：长按 E/按钮一持续推门（渐开），点按轻推一下。
        // 每帧射线仍需命中门体（看向别处即停手）；角速度超上限不再加力，杜绝旧版"一按撞飞"
        var leafRb = hit.collider.GetComponentInParent<Rigidbody>();
        if (leafRb != null && hit.collider.GetComponentInParent<HingeJoint>() != null)
        {
            var push = new Vector3(aimDir.x, 0f, aimDir.z);
            if (push.sqrMagnitude < 1e-4f) push = Vector3.forward;
            push.Normalize();
            if (leafRb.angularVelocity.magnitude < DoorMaxAngularSpeed)
            {
                if (interactHeld)
                {
                    // Acceleration 模式与门质量无关：抵着门匀加速，约 1 秒开满
                    leafRb.AddForceAtPosition(push * DoorPushAcceleration, hit.point, ForceMode.Acceleration);
                }
                else if (interactPressed)
                {
                    leafRb.AddForceAtPosition(push * DoorTapImpulse, hit.point, ForceMode.VelocityChange);
                    StartCoroutine(CampaignReturn.Show("长按 E（手柄：按住按钮一）持续推门", 2f));
                }
            }
            return;
        }

        if (!interactPressed) return;   // 以下交互只响应按下沿
        var maskHint = hit.collider.GetComponentInParent<GoldenMaskWearable>();
        if (maskHint != null && !maskHint.IsEquipped)
        {
            // 面具有专属佩戴流程：Q(按钮一)按住拿起 → R 举到面前 → R/松手戴上，不走 E
            StartCoroutine(CampaignReturn.Show("纵目面具 —— 按住 Q 拿起（手柄：按住按钮一）", 2.5f));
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
            if (gate.Locked) return;
            gate.OpenAutomatically(gate.OpenTarget);   // 按门自身配置的开幅自动推开
            Debug.Log((useTrigger ? "[手柄] 交互键" : "[桌面控制] E") + "：已推开门 " + hit.collider.name);
            return;
        }

    }
}
