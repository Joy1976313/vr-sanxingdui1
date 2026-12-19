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
    private const float HorizontalSpeed = 6f;
    private const float TakeoffSpeed = 4.2f;
    private const float AscentSpeed = 4f;
    private const float FallSpeed = 5.4f;
    private const float GlideSinkSpeed = 1.8f;
    private const float DiveSpeed = 7f;
    private const float LiftAcceleration = 13f;
    private const float PlatformReach = 4f;

    bool flyWasHeld;
    bool[] locomotionState;
    float verticalSpeed;
    float flightCeiling;
    float recoveryHeight;
    Vector3 groundedCheckpoint;
    LocomotionProvider[] locomotion;
    Font font;
    int platform;
    bool airborne;
    CampaignTool bird;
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
        bird = CampaignTool.AddTo(GameObject.Find("神鸟 · 底部石台"),false);
        PlaceAtEntrance();
        groundedCheckpoint = player.position;
        flightCeiling = landings[0].y;
        recoveryHeight = landings[0].y;
        foreach (var landing in landings)
        {
            flightCeiling = Mathf.Max(flightCeiling, landing.y);
            recoveryHeight = Mathf.Min(recoveryHeight, landing.y);
        }
        flightCeiling += 12f;
        recoveryHeight -= 6f;
        if (bird)
        {
            // Keep XR pickup colliders usable without letting them push the player off the entrance.
            foreach (var pickup in bird.GetComponentsInChildren<Collider>())
                Physics.IgnoreCollision(body, pickup);
        }
        UpdateInstructions();
        StartCoroutine(CampaignReturn.Show("第三大关 · 悬空遗址\n抓起神鸟后按侧键2 / 空格起飞。松开升力会下沉，向前可滑翔。降到终点石台后再按起飞键归还。", 4.4f));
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
        bool flyHeld = keyboard?.spaceKey.isPressed == true ||
            right?.TryGetChildControl<ButtonControl>("primaryButton")?.isPressed == true ||
            gamepad?.buttonSouth.isPressed == true;
        bool flyPressed = (flyHeld && !flyWasHeld) || WandLink.JumpPressed;
        flyWasHeld = flyHeld;

        if (player.position.y < recoveryHeight)
        {
            StopFlying();
            MoveSafely(groundedCheckpoint);
            UpdateInstructions();
            return;
        }

        if (airborne)
        {
            if (!bird || !bird.InHand)
            {
                StopFlying();
                MoveSafely(groundedCheckpoint);
                UpdateInstructions();
                return;
            }
            MoveInAir(keyboard, gamepad, right);
            return;
        }

        if (body.isGrounded)
            RememberLanding();

        if (flyPressed && bird && bird.InHand)
        {
            if (body.isGrounded && IsNearPlatform(landings.Length - 1))
                CampaignReturn.Begin(CampaignReturn.Artifact.Bird);
            else
                TryFly();
        }
        UpdateInstructions();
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
        if (!bird || !bird.InHand || airborne || !body.isGrounded) return false;
        groundedCheckpoint = player.position;
        airborne = true;
        verticalSpeed = TakeoffSpeed;
        locomotionState = new bool[locomotion.Length];
        for (int i = 0; i < locomotion.Length; i++)
        {
            locomotionState[i] = locomotion[i].enabled;
            locomotion[i].enabled = false;
        }
        UpdateInstructions();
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

        bool ascend = WandLink.EHeld || keyboard?.qKey.isPressed == true ||
            gamepad?.rightTrigger.isPressed == true ||
            right?.TryGetChildControl<ButtonControl>("triggerPressed")?.isPressed == true;
        bool descend = WandLink.FHeld || keyboard?.fKey.isPressed == true ||
            gamepad?.leftTrigger.isPressed == true ||
            right?.TryGetChildControl<ButtonControl>("gripPressed")?.isPressed == true;

        var eye = Camera.main;
        Vector3 forward = Vector3.ProjectOnPlane(eye ? eye.transform.forward : player.forward, Vector3.up);
        if (forward.sqrMagnitude < .001f) forward = Vector3.ProjectOnPlane(player.forward, Vector3.up);
        forward.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, forward);
        Vector3 velocity = (side * move.x + forward * move.y) * HorizontalSpeed;
        // CharacterController.Move handles contacts, so flight integrates its own vertical velocity.
        float gravity = Mathf.Max(.1f, -Physics.gravity.y);
        float dt = Time.deltaTime;
        if (descend)
        {
            verticalSpeed = Mathf.MoveTowards(verticalSpeed, -DiveSpeed, 1.4f * gravity * dt);
        }
        else if (ascend)
        {
            verticalSpeed = Mathf.MoveTowards(verticalSpeed, AscentSpeed, LiftAcceleration * dt);
        }
        else
        {
            float terminalSink = Mathf.Lerp(FallSpeed, GlideSinkSpeed, Mathf.Max(0f, move.y));
            verticalSpeed = Mathf.MoveTowards(verticalSpeed, -terminalSink, gravity * dt);
        }
        velocity.y = verticalSpeed;

        Vector3 displacement = velocity * dt;
        if (displacement.y > 0f)
        {
            float headroom = Mathf.Max(0f, flightCeiling - player.position.y);
            if (displacement.y >= headroom) verticalSpeed = 0f;
            displacement.y = Mathf.Min(displacement.y, headroom);
        }
        var collision = body.Move(displacement);
        if ((collision & CollisionFlags.Above) != 0 && verticalSpeed > 0f)
            verticalSpeed = 0f;
        if (displacement.y < 0f && (collision & CollisionFlags.Below) != 0)
        {
            StopFlying();
            RememberLanding();
            UpdateInstructions();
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

    void UpdateInstructions()
    {
        instructions.text = airborne ?
            "摇杆 / WASD 转向 · 扳机 / Q 上升 · 侧键1 / F 加速下降" :
            !bird || !bird.InHand ? "先抓起神鸟（扳机 / E）" :
            body.isGrounded && IsNearPlatform(landings.Length - 1) ?
            "侧键2 / 空格 / A：带神鸟返回大厅" :
            "侧键2 / 空格 / A：起飞 · 飞向终点石台";
    }
}
