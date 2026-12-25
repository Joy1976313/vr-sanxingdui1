using System.Collections.Generic;
using UnityEngine.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.XR;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Jump;

[DefaultExecutionOrder(-10000)]
public sealed class ValleyFlight : MonoBehaviour
{
    [SerializeField] Transform player;
    [SerializeField] CharacterController body;
    [SerializeField] Vector3[] landings;
    [SerializeField] Collider arrivalFloor;
    [SerializeField] Text instructions;
    [Header("神鸟 · 跳跃")]
    [SerializeField, Min(.1f), Tooltip("普通跳跃的起跳速度（米/秒）")]
    float normalJumpSpeed = DesktopControls.JumpSpeed;
    [SerializeField, Min(.1f), Tooltip("神鸟激活时的起跳速度（米/秒）")]
    float birdJumpSpeed = 9.5f;
    [SerializeField, Range(.1f, 1f), Tooltip("神鸟激活时的重力倍率")]
    float birdGravityScale = .32f;
    [SerializeField, Min(0f), Tooltip("停止张手或松开 Q 后，神鸟能力保留的秒数")]
    float openPalmGraceSeconds = .5f;
    [SerializeField, Min(.1f), Tooltip("神鸟激活时的空中移动速度（米/秒）")]
    float birdAirSpeed = 7.3f;
    [Header("通关判定 · 神鸟祭台")]
    [SerializeField, Tooltip("通关判定盒中心：末圆台后方的东祭台——神鸟雕塑所在的石台顶面")]
    Vector3 finishCenter = new Vector3(53.5f, 22.94f, 29.3f);
    [SerializeField, Tooltip("通关判定盒半尺寸（米）——Y/Z 向下覆盖到石阶顶往下的三级台阶，X 覆盖整段台阶宽度")]
    Vector3 finishHalfSize = new Vector3(5.5f, 2.7f, 4.9f);
    [Header("祭台到达仪式")]
    [SerializeField, Tooltip("到达判定盒中心：东侧平台(石阶底面所在平台，含石阶与祭台)")]
    Vector3 arrivalCenter = new Vector3(53.5f, 21.8f, 25.2f);
    [SerializeField, Tooltip("到达判定盒半尺寸（米）")]
    Vector3 arrivalHalfSize = new Vector3(21.0f, 3.5f, 5.4f);

    private const float PlatformReach = 4f;

    bool jumpWasHeld;
    bool birdPowerActive;
    double lastBirdActivationTime = double.NegativeInfinity;
    bool[] locomotionState;
    float verticalSpeed;
    float recoveryHeight;
    Vector3 groundedCheckpoint;
    LocomotionProvider[] locomotion;
    Font font;
    int platform;
    bool airborne;
    CampaignTool bird;
    AltarArrivalRitual ritual;
    bool arrivalRitualTriggered;
    readonly List<GameObject> dormantRoots = new();

    public int CurrentPlatform => platform;

    /// <summary>调试跳关用：把飞行进度直接设到第 index 座圆台（配合 DebugSkipTool 传送圆台点位）。</summary>
    public void DebugSetPlatform(int index)
    {
        StopFlying();
        platform = Mathf.Clamp(index, 0, landings.Length - 1);
        groundedCheckpoint = landings[platform] + Vector3.up * .08f;
        UpdateInstructions();
    }
    public bool IsFlying => airborne;
    internal float GravityScale => birdPowerActive ? birdGravityScale : 1f;
    public Vector3 Landing(int index) => landings[index];

    public void Configure(Transform rig, CharacterController collider, Vector3[] route, Text hint)
    {
        player = rig;
        body = collider;
        landings = route;
        instructions = hint;
    }

    void Awake()
    {
        if (ValleyGate.IsPreloading && SceneManager.GetActiveScene() != gameObject.scene)
        {
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                if (root == gameObject || !root.activeSelf) continue;
                dormantRoots.Add(root);
                root.SetActive(false);
            }
            enabled = false;
            return;
        }
        Initialize();
    }

    internal void ActivateValley()
    {
        foreach (var root in dormantRoots) root.SetActive(true);
        dormantRoots.Clear();
        Initialize();
        enabled = true;
    }

    private void Initialize()
    {
        var jump = player.GetComponentInChildren<JumpProvider>();
        if (jump) jump.enabled = false;
        locomotion = player.GetComponentsInChildren<LocomotionProvider>();
        font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei" }, 32);
        if(font) instructions.font = font;
        birdHint = CampaignReturn.SetupHint(instructions);
        bird = CampaignTool.AddTo(GameObject.Find("神鸟 · 底部石台"),false);
        PlaceAtEntrance();
        groundedCheckpoint = player.position;
        recoveryHeight = landings[0].y;
        foreach (var landing in landings)
            recoveryHeight = Mathf.Min(recoveryHeight, landing.y);
        recoveryHeight -= 6f;
        if (bird)
        {
            // Keep XR pickup colliders usable without letting them push the player off the entrance.
            foreach (var pickup in bird.GetComponentsInChildren<Collider>())
                Physics.IgnoreCollision(body, pickup);
        }
        ritual = GetComponent<AltarArrivalRitual>();
        if (ritual == null) ritual = gameObject.AddComponent<AltarArrivalRitual>();
        UpdateInstructions();
        StartCoroutine(CampaignReturn.Show("第三大关 · 悬空遗址\n拾取神鸟后，保持五指张开或按住 Q 激活。按空格 / 侧键2 跳跃，用 WASD / 摇杆调整落点。", 4.4f));
    }

    private void PlaceAtEntrance()
    {
        Vector3 feet = landings[0];
        Physics.SyncTransforms();
        if (arrivalFloor)
        {
            var ray = new Ray(feet + Vector3.up * 2f, Vector3.down);
            if (arrivalFloor.Raycast(ray, out RaycastHit surface, 4f))
                feet.y = surface.point.y;
            else
                Debug.LogWarning("The valley entrance floor was not found at the first landing.", this);
        }

        // Account for the capsule's foot offset and leave a small gap for grounding.
        float capsuleFoot = body.center.y - body.height * .5f;
        MoveSafely(feet + Vector3.up * (.02f - capsuleFoot));
    }

    void OnDestroy()
    {
        if(font) Destroy(font);
    }

    void Update()
    {
        var keyboard = Keyboard.current;
        var gamepad = Gamepad.current;
        var right = GetRightController();
        bool jumpHeld = keyboard?.spaceKey.isPressed == true ||
            right?.TryGetChildControl<ButtonControl>("primaryButton")?.isPressed == true ||
            gamepad?.buttonSouth.isPressed == true;
        bool jumpPressed = (jumpHeld && !jumpWasHeld) || WandLink.JumpPressed;
        jumpWasHeld = jumpHeld;
        UpdateBirdPower(keyboard?.qKey.isPressed == true);

        if (player.position.y < recoveryHeight)
        {
            StopFlying();
            MoveSafely(groundedCheckpoint);
            UpdateInstructions();
            return;
        }

        if (airborne)
        {
            MoveInAir(keyboard, gamepad, right);
            UpdateInstructions();
            return;
        }

        if (body.isGrounded)
            RememberLanding();

        // 到达石阶底面所在的东侧平台 → 触发一次祭台到达仪式(祭台苏醒)
        if (!arrivalRitualTriggered && body.isGrounded && IsAtArrivalPlatform())
        {
            arrivalRitualTriggered = true;
            if (ritual != null) ritual.Begin();
        }

        if (jumpPressed && body.isGrounded)
        {
            if (bird && bird.InHand && IsAtFinish())
                CampaignReturn.Begin(CampaignReturn.Artifact.Bird);
            else
                TryFly();
        }
        UpdateInstructions();
    }

    private void UpdateBirdPower(bool activationKeyHeld)
    {
        if (!bird || !bird.InHand)
        {
            lastBirdActivationTime = double.NegativeInfinity;
            birdPowerActive = false;
            return;
        }

        var gesture = GestureLink.Instance;
        double now = Time.realtimeSinceStartupAsDouble;
        bool openPalm = gesture && gesture.Connected && gesture.Current == "Open_Palm";
        // Measure grace from the last open-palm packet, including when the host stops sending.
        if (activationKeyHeld)
            lastBirdActivationTime = now;
        else if (openPalm)
            lastBirdActivationTime = System.Math.Max(lastBirdActivationTime, now - gesture.SecondsSinceHandSeen);

        birdPowerActive = activationKeyHeld || openPalm ||
            now - lastBirdActivationTime < openPalmGraceSeconds;
    }

    private static XRController GetRightController()
    {
        foreach (var device in InputSystem.devices)
            if (device is XRController controller)
                foreach (var usage in device.usages)
                    if (usage == CommonUsages.RightHand) return controller;
        return null;
    }

    public bool TryFly()
    {
        if (airborne || !body.isGrounded) return false;

        airborne = true;
        verticalSpeed = birdPowerActive ? birdJumpSpeed : normalJumpSpeed;
        locomotionState = new bool[locomotion.Length];
        for (int i = 0; i < locomotion.Length; i++)
        {
            locomotionState[i] = locomotion[i].enabled;
            locomotion[i].enabled = false;
        }
        return true;
    }

    private void MoveInAir(Keyboard keyboard, Gamepad gamepad, XRController right)
    {
        Vector2 move = WandLink.MoveInput;
        if (gamepad != null) move += gamepad.leftStick.ReadValue();
        if (right != null)
            move += right.TryGetChildControl<Vector2Control>("primary2DAxis")?.ReadValue() ?? Vector2.zero;
        if (keyboard != null)
        {
            move.x += (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
            move.y += (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
        }
        move = Vector2.ClampMagnitude(move, 1f);

        var eye = Camera.main;
        Vector3 forward = Vector3.ProjectOnPlane(eye ? eye.transform.forward : player.forward, Vector3.up);
        if (forward.sqrMagnitude < .001f) forward = Vector3.ProjectOnPlane(player.forward, Vector3.up);
        forward.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, forward);
        float airSpeed = birdPowerActive ? birdAirSpeed : DesktopControls.WalkSpeed;
        Vector3 velocity = (side * move.x + forward * move.y) * airSpeed;

        float dt = Time.deltaTime;
        verticalSpeed += DesktopControls.GravityAcceleration * GravityScale * dt;
        velocity.y = verticalSpeed;

        Vector3 displacement = velocity * dt;
        var collision = body.Move(displacement);
        if ((collision & CollisionFlags.Above) != 0 && verticalSpeed > 0f)
            verticalSpeed = 0f;
        if (displacement.y < 0f && (collision & CollisionFlags.Below) != 0)
        {
            StopFlying();
            RememberLanding();
        }
    }

    private void StopFlying()
    {
        if (!airborne) return;
        airborne = false;
        verticalSpeed = 0f;
        for (int i = 0; i < locomotion.Length; i++)
            if (locomotion[i]) locomotion[i].enabled = locomotionState[i];
    }

    private bool IsNearPlatform(int index)
    {
        Vector3 offset = player.position - landings[index];
        return Mathf.Abs(offset.y) <= 1.2f && Vector3.ProjectOnPlane(offset, Vector3.up).sqrMagnitude <= PlatformReach * PlatformReach;
    }

    /// <summary>玩家是否站在末圆台后方、神鸟雕塑所在的祭台平面上（通关判定区）。</summary>
    private bool IsAtFinish()
    {
        Vector3 offset = player.position - finishCenter;
        return Mathf.Abs(offset.x) <= finishHalfSize.x &&
               Mathf.Abs(offset.y) <= finishHalfSize.y &&
               Mathf.Abs(offset.z) <= finishHalfSize.z;
    }

    /// <summary>玩家是否到达石阶底面所在的东侧平台（东祭台到达仪式触发区）。</summary>
    private bool IsAtArrivalPlatform()
    {
        Vector3 offset = player.position - arrivalCenter;
        return Mathf.Abs(offset.x) <= arrivalHalfSize.x &&
               Mathf.Abs(offset.y) <= arrivalHalfSize.y &&
               Mathf.Abs(offset.z) <= arrivalHalfSize.z;
    }

    private void RememberLanding()
    {
        for (int i = 0; i < landings.Length; i++)
        {
            if (!IsNearPlatform(i)) continue;
            platform = i;
            groundedCheckpoint = player.position;
            break;
        }
    }

    void MoveSafely(Vector3 point)
    {
        body.enabled = false;
        player.position = point;
        body.enabled = true;
    }

    private Canvas birdHint;
    private void LateUpdate()
    {
        if (birdHint) CampaignReturn.CenterHint(birdHint, Camera.main, gameObject.scene == UnityEngine.SceneManagement.SceneManager.GetActiveScene());
    }

    void UpdateInstructions()
    {
        string hint = !bird || !bird.InHand ? "拾取神鸟（按钮一 / E）" :
            !airborne && body.isGrounded && IsAtFinish() ?
            "侧键2 / 空格 / A：带神鸟返回大厅" :
            airborne ?
                (birdPowerActive ? "神鸟已激活" : "普通重力") + " · 摇杆 / WASD 调整落点" :
                birdPowerActive ? "神鸟已激活 · 空格 / 侧键2 强化跳跃" :
                "五指张开 / 按住 Q 激活神鸟 · 空格 / 侧键2 跳跃";
        if (instructions.text != hint) instructions.text = hint;
    }

    // —— 神鸟调参面板（F1 调试模式下显示于右上角、眼动状态条下方；只改运行时值，退出 Play 即失效）——
    const float GravityBase = -DesktopControls.GravityAcceleration;   // 14：滑条按 m/s² 显示，写入时换算回倍率

    void OnGUI()
    {
        if (!DebugMode.Enabled) return;
        var rect = new Rect(Screen.width - 336f, 58f, 324f, 186f);
        GUI.Box(rect, "神鸟调参 · 运行时生效（退出 Play 失效）");
        GUILayout.BeginArea(new Rect(rect.x + 10f, rect.y + 24f, rect.width - 20f, rect.height - 32f));

        GUILayout.Label($"<b>神鸟重力</b>　{GravityBase * birdGravityScale:F2} m/s²（{birdGravityScale:F2}×）");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("-0.5", GUILayout.Width(44))) birdGravityScale -= .5f / GravityBase;
        if (GUILayout.Button("-0.1", GUILayout.Width(44))) birdGravityScale -= .1f / GravityBase;
        birdGravityScale = GUILayout.HorizontalSlider(birdGravityScale, 0f, 9.8f / GravityBase);
        if (GUILayout.Button("+0.1", GUILayout.Width(44))) birdGravityScale += .1f / GravityBase;
        if (GUILayout.Button("+0.5", GUILayout.Width(44))) birdGravityScale += .5f / GravityBase;
        birdGravityScale = Mathf.Clamp(birdGravityScale, 0f, 9.8f / GravityBase);
        GUILayout.EndHorizontal();

        GUILayout.Space(4f);
        GUILayout.Label($"<b>神鸟起跳初速</b>　{birdJumpSpeed:F2} m/s");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("-0.5", GUILayout.Width(44))) birdJumpSpeed -= .5f;
        if (GUILayout.Button("-0.1", GUILayout.Width(44))) birdJumpSpeed -= .1f;
        birdJumpSpeed = GUILayout.HorizontalSlider(birdJumpSpeed, 4.6f, 10f);
        if (GUILayout.Button("+0.1", GUILayout.Width(44))) birdJumpSpeed += .1f;
        if (GUILayout.Button("+0.5", GUILayout.Width(44))) birdJumpSpeed += .5f;
        birdJumpSpeed = Mathf.Clamp(birdJumpSpeed, 4.6f, 10f);
        GUILayout.EndHorizontal();

        GUILayout.Space(4f);
        float gravity = GravityBase * birdGravityScale;
        GUILayout.Label(gravity < .05f
            ? "预计最大跳高：∞（重力≈0，跳起后不回落）"
            : $"预计最大跳高 ≈ {birdJumpSpeed * birdJumpSpeed / (2f * gravity):F1} 米　·　空中速度 {birdAirSpeed:F1} m/s");

        GUILayout.Space(2f);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("恢复默认", GUILayout.Height(22f)))
        {
            birdGravityScale = .32f;
            birdJumpSpeed = 9.5f;
        }
        if (GUILayout.Button("打印当前值", GUILayout.Height(22f)))
            Debug.Log($"[神鸟调参] birdGravityScale={birdGravityScale:F3}（重力 {gravity:F2} m/s²）" +
                      $" birdJumpSpeed={birdJumpSpeed:F2}（预计跳高 {(gravity < .05f ? "∞" : (birdJumpSpeed * birdJumpSpeed / (2f * gravity)).ToString("F1"))} 米）" +
                      " —— 数值确认后把这两项写回场景/代码默认值并提交");
        GUILayout.EndHorizontal();

        GUILayout.EndArea();
    }
}
