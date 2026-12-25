using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

[RequireComponent(typeof(XRGrabInteractable))]
public sealed class GoldenMaskWearable : MonoBehaviour
{
    [SerializeField] private GameObject revealedRoute;
    [SerializeField] private GameObject instruction;
    [Tooltip("路线显示时长（秒）。到时自动熄灭，凭记忆行走。")]
    [SerializeField] private float revealSeconds = 1f;
    private XRGrabInteractable grab;
    private Rigidbody body;
    private Vector3 restPosition;
    private Quaternion restRotation;
    private bool equipped;

    // —— 桌面/手柄佩戴流程（对应 VR 手势：抓起 → 举到脸前 → 松手戴上） ——
    // 键盘：Q 按住拿起，R 举到面前 / 戴上；松开 Q 放回祭台（在脸前松开=戴上）
    // 手柄：按钮一拿起，抬腕或持续按住举到面前，松开戴上
    // 手势（GestureLink，MediaPipe 摄像头）：张开手掌=拿起，握拳=戴上（举起动画后自动佩戴），
    //       手离开画面超过宽限=放回祭台（等效松开 Q）。三条通道并联，键位语义两步并作两步。
    enum DesktopWearState { Idle, Held, Raising, AtFace }
    DesktopWearState desktopState = DesktopWearState.Idle;
    bool desktopByWand;        // 本次拿起是否来自手柄按钮一（"举到面前"可用指向抬高手势）
    bool prevGrabHeld;
    float wandHeldSeconds;
    float pickupPitch;
    bool pickupAimValid;
    static float WandPitch => Mathf.Asin(Mathf.Clamp(WandLink.AimDirection.y, -1f, 1f)) * Mathf.Rad2Deg;
    bool pickedByGesture;      // 本次拿起来自手势（张开手掌）
    bool gestureWear;          // 已确认握拳，举起动画结束后直接佩戴
    bool prevPalm, prevFist;   // 手势边沿检测（当前值 vs 上一帧值）
    float raiseT;
    const float GrabDistance = 2.8f;   // 离祭台面具的距离阈值
    const float GestureHandLostSeconds = 1.5f;   // 手离开画面这么久 = 放回祭台

    /// <summary>佩戴成功（One-shot）。RouteRevealZone 等系统监听此事件。</summary>
    public event System.Action OnWorn;

    private Canvas maskHint;

    private void LateUpdate()
    {
        if (!maskHint || !maskHint.gameObject.activeInHierarchy) return;
        var eye = Camera.main;
        CampaignReturn.CenterHint(maskHint, eye, eye && !equipped && !grab.isSelected &&
            desktopState == DesktopWearState.Idle && Vector3.Distance(eye.transform.position, restPosition) < 4f);
    }

    private System.Collections.IEnumerator Start()
    {
        if (gameObject.scene.name != "MaskTrial_L01") yield break;
        yield return null;
        var eye = Camera.main;
        if (!eye || equipped || eye.gameObject.scene != gameObject.scene) yield break;
        var origin = eye.GetComponentInParent<Unity.XR.CoreUtils.XROrigin>();
        var heading = Vector3.ProjectOnPlane(restPosition - eye.transform.position, Vector3.up);
        if (origin && heading.sqrMagnitude > .01f && heading.sqrMagnitude < 64f)
            origin.MatchOriginUpCameraForward(Vector3.up, heading.normalized);
    }

    private void Awake()
    {
        if (instruction) maskHint = CampaignReturn.SetupHint(instruction.GetComponentInChildren<UnityEngine.UI.Text>(true));
        grab = GetComponent<XRGrabInteractable>();
        body = GetComponent<Rigidbody>();
        restPosition = transform.position;
        restRotation = transform.rotation;
        grab.selectExited.AddListener(TryWear);
    }

    private void OnDestroy() => grab.selectExited.RemoveListener(TryWear);

    private void Update()
    {
        if (!equipped && !grab.isSelected && transform.position.y < restPosition.y - 2.2f)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.position = restPosition;
            body.rotation = restRotation;
        }

        if (equipped) return;
        if (desktopState != DesktopWearState.Idle && !DesktopControls.Active)
            DesktopDrop(true);                     // F4 切走：面具放回祭台

        var kb = Keyboard.current;
        bool grabHeld = (kb != null && kb.qKey.isPressed) || WandLink.EHeld;
        bool rEdge = kb != null && kb.rKey.wasPressedThisFrame;
        bool wristRaised = desktopByWand && pickupAimValid && WandLink.AimValid &&
                           WandPitch >= pickupPitch + 12f;

        // 手势通道（GestureLink）：Python 宿主已防抖，这里只做边沿；拿起后"手在画面"等效 Q 按住
        var link = GestureLink.Instance;
        bool palmEdge = link != null && link.Current == "Open_Palm" && !prevPalm;
        bool fistEdge = link != null && link.Current == "Closed_Fist" && !prevFist;
        bool gestureHolding = pickedByGesture && link != null &&
                              link.SecondsSinceHandSeen < GestureHandLostSeconds;

        switch (desktopState)
        {
            case DesktopWearState.Idle:
                if (DesktopControls.Active && palmEdge)
                    TryGestureGrab();
                if (DesktopControls.Active && grabHeld && !prevGrabHeld)
                    TryDesktopGrab();
                break;

            case DesktopWearState.Held:
                FollowCamera(new Vector3(0f, -0.18f, 0.5f), 8f, 180f);   // 胸前悬浮，面朝玩家
                if (!grabHeld && !gestureHolding) { DesktopDrop(false); break; }
                if (fistEdge)                                            // 手势第二拍：握拳 = 戴上
                {
                    desktopState = DesktopWearState.Raising;
                    raiseT = 0f;
                    gestureWear = true;
                    StartCoroutine(CampaignReturn.Show("握拳确认 —— 正在戴上面具", 2f));
                    break;
                }
                if (desktopByWand && WandLink.EHeld) wandHeldSeconds += Time.deltaTime;
                if (rEdge || wristRaised || (desktopByWand && wandHeldSeconds >= 0.9f))
                {
                    desktopState = DesktopWearState.Raising;
                    raiseT = 0f;
                    if (!desktopByWand) StartCoroutine(CampaignReturn.Show("面具正在举起", 0.35f));
                }
                break;

            case DesktopWearState.Raising:
                raiseT += Time.deltaTime / 0.35f;
                FollowCamera(new Vector3(0f, -0.02f, 0.14f), 12f, 0f);   // 升到眼前，转为佩戴朝向
                if (!grabHeld && !gestureHolding) { DesktopDrop(false); break; }
                if (raiseT >= 1f)
                {
                    if (gestureWear)                                     // 手势流程：举起动画走完直接佩戴
                    {
                        DesktopEquip();
                        desktopState = DesktopWearState.Idle;
                        break;
                    }
                    desktopState = DesktopWearState.AtFace;
                    StartCoroutine(CampaignReturn.Show(desktopByWand
                        ? "松开按钮一，戴上面具" : "松开 Q 或再按 R 戴上面具", 3f));
                }
                break;

            case DesktopWearState.AtFace:
                FollowCamera(new Vector3(0f, -0.02f, 0.14f), 12f, 0f);
                if (rEdge || fistEdge || !grabHeld)                      // 握拳在键盘/手柄流程里也等效"戴上"
                {
                    DesktopEquip();              // 脸前松手/按 R = 戴上（与 VR 手势同构）
                    desktopState = DesktopWearState.Idle;
                }
                break;
        }

        prevGrabHeld = grabHeld;

        prevPalm = link != null && link.Current == "Open_Palm";
        prevFist = link != null && link.Current == "Closed_Fist";
    }

    // —— 桌面/手柄佩戴流程的驱动方法 ——

    private void TryDesktopGrab()
    {
        var cam = Camera.main;
        if (cam == null) return;
        if ((cam.transform.position - restPosition).magnitude > GrabDistance) return;
        bool byKeyboard = kbPressedQ();
        desktopByWand = !byKeyboard && WandLink.EHeld;
        wandHeldSeconds = 0f;
        pickupAimValid = desktopByWand && WandLink.AimValid;
        pickupPitch = WandPitch;
        body.isKinematic = true;
        SetColliders(false);
        desktopState = DesktopWearState.Held;
        StartCoroutine(CampaignReturn.Show(desktopByWand
            ? "轻抬手腕或继续按住，等面具到眼前" : "按 R 举起面具，松开 Q 放回祭台", desktopByWand ? 0.9f : 3f));
    }

    private bool kbPressedQ() => Keyboard.current != null && Keyboard.current.qKey.isPressed;

    // 手势第一拍：对摄像头张开手掌 = 拿起（距离规则与 Q 拿起一致）
    private void TryGestureGrab()
    {
        var cam = Camera.main;
        if (cam == null) return;
        if ((cam.transform.position - restPosition).magnitude > GrabDistance)
        {
            StartCoroutine(CampaignReturn.Show("走近祭台，再对摄像头张开手掌拿起面具", 2.5f));
            return;
        }
        pickedByGesture = true;
        gestureWear = false;
        desktopByWand = false;
        body.isKinematic = true;
        SetColliders(false);
        desktopState = DesktopWearState.Held;
        StartCoroutine(CampaignReturn.Show("已拿起纵目面具 —— 对摄像头握拳戴上（手移出画面放回）", 3f));
    }

    // 面具跟随视线：held=胸前展示正面（180°），举到面前=佩戴朝向（0°，与 TryWear 一致）
    private void FollowCamera(Vector3 localOffset, float smooth, float yawFlip)
    {
        var cam = Camera.main;
        if (cam == null) return;
        var target = cam.transform.TransformPoint(localOffset);
        float k = Mathf.Clamp01(smooth * Time.deltaTime);
        transform.position = Vector3.Lerp(transform.position, target, k);
        transform.rotation = Quaternion.Slerp(transform.rotation,
            cam.transform.rotation * Quaternion.Euler(0f, yawFlip, 0f), k);
    }

    private void DesktopDrop(bool silent)
    {
        desktopState = DesktopWearState.Idle;
        pickedByGesture = false;
        gestureWear = false;
        SetColliders(true);
        body.isKinematic = false;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        transform.SetPositionAndRotation(restPosition, restRotation);
        if (!silent) StartCoroutine(CampaignReturn.Show("面具已放回祭台", 2f));
    }

    private void SetColliders(bool enabled)
    {
        foreach (var collider in GetComponentsInChildren<Collider>()) collider.enabled = enabled;
    }

    private void TryWear(SelectExitEventArgs args)
    {
        var camera = Camera.main;
        if (args.isCanceled || equipped || camera == null) return;
        Vector3 relative = camera.transform.InverseTransformPoint(transform.position);
        if (relative.z < .06f || relative.z > .42f || Mathf.Abs(relative.x) > .23f || Mathf.Abs(relative.y) > .25f)
            return;

        equipped = true;
        instruction.SetActive(false);
        // The mask sits just in front of the face. Its exterior is hidden from
        // the wearer, while the level's hidden guidance becomes visible.
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        body.isKinematic = true;
        grab.enabled = false;
        foreach (var collider in GetComponentsInChildren<Collider>()) collider.enabled = false;
        foreach (var renderer in GetComponentsInChildren<Renderer>()) renderer.enabled = false;
        transform.SetParent(camera.transform, false);
        transform.localPosition = new Vector3(0f, -.025f, .13f);
        transform.localRotation = Quaternion.identity;
        OnWorn?.Invoke();
    }

    /// <summary>佩戴后路线只亮 revealSeconds 秒即熄灭——"看一眼，凭记忆走"。</summary>
    public void RevealRouteBriefly()
    {
        Debug.Log($"[视路] RevealRouteBriefly: equipped={equipped} route={(revealedRoute != null ? revealedRoute.name : "null")} routeActiveInHierarchy={(revealedRoute != null ? revealedRoute.activeInHierarchy.ToString() : "-")}");
        if (!equipped || revealedRoute == null) return;
        StopAllCoroutines();           // 防上一次显形协程残留，开关交错
        StartCoroutine(RevealRoutine());
    }

    private System.Collections.IEnumerator RevealRoutine()
    {
        revealedRoute.SetActive(true);
        int visibleBars = 0;
        foreach (var r in revealedRoute.GetComponentsInChildren<Renderer>(false))
            if (r.enabled) visibleBars++;
        Debug.Log($"[视路] 显形中: 组已激活, 可见发光条 {visibleBars} 条");
        yield return new WaitForSeconds(revealSeconds);
        revealedRoute.SetActive(false);
        Debug.Log("[视路] 显形结束, 组已隐藏");
    }

    /// <summary>桌面键鼠模式（F4，DesktopControls）专用：注视按 E 直接佩戴，等效"抓起送到脸前松手"。</summary>
    public void DesktopEquip()
    {
        var camera = Camera.main;
        if (equipped || camera == null) return;
        equipped = true;
        pickedByGesture = false;
        gestureWear = false;
        if (instruction != null) instruction.SetActive(false);
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        body.isKinematic = true;
        grab.enabled = false;
        foreach (var collider in GetComponentsInChildren<Collider>()) collider.enabled = false;
        foreach (var renderer in GetComponentsInChildren<Renderer>()) renderer.enabled = false;
        transform.SetParent(camera.transform, false);
        transform.localPosition = new Vector3(0f, -.025f, .13f);
        transform.localRotation = Quaternion.identity;
        OnWorn?.Invoke();
        Debug.Log("[面具] 桌面模式已佩戴纵目面具，视路显形已解锁");
    }

    /// <summary>是否已佩戴（RouteRevealZone 判断玩家有没有资格触发显形）。</summary>
    public bool IsEquipped => equipped;
}
