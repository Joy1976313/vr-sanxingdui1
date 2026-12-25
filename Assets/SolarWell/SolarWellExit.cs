using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

public sealed class SolarWellExit : MonoBehaviour
{
    private const string TargetScene = "Assets/SolarWell/Scenes/SolarWell.unity";

    [SerializeField] private Material doorwayGlow;
    [SerializeField] private Transform leftDoor;
    [SerializeField] private Transform rightDoor;
    [Tooltip("Allows pushing the door while the drawing-completion interaction is being developed.")]
    [SerializeField] private bool allowPreviewPush = true;

    internal static SolarWellExit ActiveDrawingDoor { get; private set; }

    private PushGate gate;
    private DoorGlyphTrace glyph;
    private bool showedDrawingHint;
    private Collider leftSurface;
    private Collider rightSurface;
    internal static bool IsPreparing { get; private set; }
    private AsyncOperation sceneLoad;
    private SolarDialPuzzle puzzle;
    private SolarWellArrival arrival;
    private bool handedOff;
    private XROrigin player;
    private Camera playerCamera;
    private Vector3 closedDoor;
    private float openedAt;
    private bool opening;
#if UNITY_EDITOR
    private Camera desktopCamera;
    private float? previousEyeDepth;
#endif

    private void Awake()
    {
        closedDoor = transform.InverseTransformPoint(leftDoor.position);
        glyph = new DoorGlyphTrace(transform, leftDoor, rightDoor, closedDoor.z - .159f);
        gate = gameObject.AddComponent<PushGate>();
        gate.leftHinge = leftDoor;
        gate.rightHinge = rightDoor;
        leftSurface = AddPushSurface(leftDoor, .47f);
        rightSurface = AddPushSurface(rightDoor, -.47f);

        var interaction = new GameObject("Solar Well door interaction");
        interaction.SetActive(false);
        interaction.transform.SetParent(transform, false);
        var interactable = interaction.AddComponent<XRSimpleInteractable>();
        interactable.colliders.Add(leftSurface);
        interactable.colliders.Add(rightSurface);
        interactable.selectEntered.AddListener(_ => TryPreviewPush());
        interaction.SetActive(true);
    }

    private void OnEnable()
    {
        glyph ??= new DoorGlyphTrace(transform, leftDoor, rightDoor, closedDoor.z - .159f);
        ActiveDrawingDoor = this;
    }

    private void OnDisable()
    {
        if (ActiveDrawingDoor == this) ActiveDrawingDoor = null;
    }

    private void Start()
    {
        puzzle = FindFirstObjectByType<SolarDialPuzzle>();
        player = FindFirstObjectByType<XROrigin>();
        playerCamera = player ? player.Camera : Camera.main;
        if (allowPreviewPush && player && player.Origin.TryGetComponent<CharacterController>(out var controller))
            controller.gameObject.AddComponent<SolarWellDoorContact>().Exit = this;
    }

    private static Collider AddPushSurface(Transform hinge, float centerX)
    {
        var surface = new GameObject("Door push surface");
        surface.transform.SetParent(hinge, false);
        var collider = surface.AddComponent<BoxCollider>();
        collider.center = new Vector3(centerX, 1.62f, -.22f);
        collider.size = new Vector3(.94f, 3.24f, .15f);
        return collider;
    }

    internal void OnPlayerPush(ControllerColliderHit hit)
    {
        if ((hit.collider == leftSurface || hit.collider == rightSurface) &&
            Vector3.Dot(hit.moveDirection, transform.forward) > .35f)
            TryPreviewPush();
    }

    private void TryPreviewPush()
    {
        // The staff's ray operates the door in the campaign.
        if (allowPreviewPush && !FindFirstObjectByType<SolarDialPuzzle>())
            OpenAfterDrawing();
    }

    internal bool TraceWithStaff(Ray ray, bool held, out Vector3 point)
    {
        point = default;
        if (opening || CampaignReturn.Offering) return false;
        if (!held)
        {
            glyph.Release();
            return false;
        }

        if (puzzle && !puzzle.ExitIsOpen) return false;
        if (!glyph.Draw(ray, out point)) return false;
        drawingStarted = true;
        if (glyph.Complete) OpenAfterDrawing();
        return true;
    }

    public void OpenAfterDrawing()
    {
        if (opening || CampaignReturn.Offering) return;
        if (!glyph.Complete)
        {
            ShowDrawingHint();
            return;
        }
        if (puzzle)
        {
            var staff = FindFirstObjectByType<CampaignTool>();
            if (!puzzle.ExitIsOpen || !staff || !staff.IsStaff || !staff.InHand)
            {
                Debug.LogWarning("[太阳井门] 开门条件未满足：" +
                    (!puzzle.IsComplete ? "太阳盘未复原(还差碎片) " : !puzzle.ExitIsOpen ? "太阳盘铜门正在开启 " : "") +
                    (staff == null || !staff.IsStaff ? "金杖不在场景 " : "") +
                    (staff != null && staff.IsStaff && !staff.InHand ? "金杖不在手上" : ""));
                return;
            }
        }
        // Cover only the empty space behind the door during handoff.
        if (doorwayGlow)
        {
            var glow = GameObject.CreatePrimitive(PrimitiveType.Quad);
            glow.name = "Solar well threshold";
            glow.GetComponent<Collider>().enabled = false;
            glow.transform.SetParent(transform, false);
            glow.transform.localPosition = new Vector3(0, 1.54f, closedDoor.z - .038f);
            glow.transform.localScale = new Vector3(1.83f, 3.12f, 1f);
            var surface = glow.GetComponent<Renderer>();
            surface.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            surface.sharedMaterial = doorwayGlow;
            var props = new MaterialPropertyBlock();
            props.SetFloat("_Opening", .08f);
            surface.SetPropertyBlock(props);
        }
        opening = true;
        openedAt = Time.unscaledTime;
        if (sceneLoad != null && !sceneLoad.isDone) sceneLoad.priority = 1;
        PrepareDestination();
    }

    private bool drawingStarted;

    private void ShowDrawingHint()
    {
        if (showedDrawingHint || drawingStarted) return;
        showedDrawingHint = true;
        StartCoroutine(CampaignReturn.Show("按住侧键 1 或 F，描出眼睛外框和瞳孔", 4.5f, () => drawingStarted));
    }

    internal void WarmUp()
    {
        if (sceneLoad == null && isActiveAndEnabled && gameObject.scene == SceneManager.GetActiveScene())
            PrepareDestination();
    }

    private void PrepareDestination()
    {
        if (sceneLoad != null) return;
        IsPreparing = true;
        sceneLoad = SceneManager.LoadSceneAsync(TargetScene, LoadSceneMode.Additive);
        sceneLoad.priority = opening ? 1 : -1;
        sceneLoad.completed += FinishPreparation;
    }

    private void FinishPreparation(AsyncOperation operation)
    {
        IsPreparing = false;
        var scene = SceneManager.GetSceneByPath(TargetScene);
        if (!this)
        {
            if (scene.isLoaded) SceneManager.UnloadSceneAsync(scene);
            return;
        }

        foreach (var root in scene.GetRootGameObjects())
            if (root.TryGetComponent<SolarWellArrival>(out arrival))
                break;
    }

    private void Update()
    {
        if (sceneLoad == null && playerCamera)
        {
            Vector3 eye = transform.InverseTransformPoint(playerCamera.transform.position);
            float depth = closedDoor.z - eye.z;
            if (Mathf.Abs(eye.x) < 2.4f && depth > .1f && depth < 7f)
                PrepareDestination();
        }
        if (!showedDrawingHint && playerCamera)
        {
            Vector3 localEye = transform.InverseTransformPoint(playerCamera.transform.position);
            float depth = closedDoor.z - localEye.z;
            if (Mathf.Abs(localEye.x) < 1.8f && depth > 0f && depth < 3.5f)
                ShowDrawingHint();
        }
#if UNITY_EDITOR
        if (!opening && allowPreviewPush)
            CheckDesktopPush();
#endif
        if (!opening || handedOff) return;

        float travel = Mathf.Clamp01((Time.unscaledTime - openedAt) / .26f);
        if (!arrival) travel = Mathf.Min(travel, .72f);
        gate.SetAngle(Mathf.SmoothStep(0f, 58f, travel));
        if (travel >= 1f)
            EnterDestination();
    }

    private void EnterDestination()
    {
        var oldScene = gameObject.scene;
        var next = arrival.gameObject.scene;
        handedOff = true;
        var staff = FindFirstObjectByType<CampaignTool>();
        if (staff && staff.IsStaff && staff.InHand) staff.TransferTo(next);
        // Swap both sets of scene roots before a camera renders this frame.
        foreach (var root in oldScene.GetRootGameObjects())
            if (root.activeSelf) root.SetActive(false);
        SceneManager.SetActiveScene(next);
        arrival.Enter();
        if (staff && staff.gameObject.scene == next) staff.EquipAfterTransfer(Camera.main);
        SceneManager.UnloadSceneAsync(oldScene);
    }

    private void OnDestroy()
    {
        if (handedOff || !arrival) return;
        var scene = arrival.gameObject.scene;
        if (scene.isLoaded)
            SceneManager.UnloadSceneAsync(scene);
    }

    private void LateUpdate()
    {
        if (!opening || !player || !playerCamera) return;

        // The tracked camera can move ahead of the character controller in the simulator.
        Vector3 eye = transform.InverseTransformPoint(playerCamera.transform.position);
        float beyondThreshold = eye.z - (closedDoor.z - .32f);
        if (beyondThreshold > 0f)
            player.Origin.transform.position -= transform.TransformVector(Vector3.forward * beyondThreshold);
    }

#if UNITY_EDITOR
    private void CheckDesktopPush()
    {
        if (!desktopCamera) desktopCamera = Camera.main;
        if (!desktopCamera) return;

        // The device simulator can move the headset independently of the capsule.
        // Test the same doorway in local space so the embedded, rotated copy works too.
        Vector3 eye = transform.InverseTransformPoint(desktopCamera.transform.position);
        Vector3 leaf = transform.InverseTransformPoint(leftDoor.position);
        float depth = eye.z - leaf.z;
        bool pushedAcross = previousEyeDepth is float previous &&
            previous < -.48f && previous > -1.65f && depth >= -.48f;
        previousEyeDepth = depth;
        if (Mathf.Abs(eye.x) > .95f || eye.y < leaf.y || eye.y > leaf.y + 3.25f)
            return;

        var mouse = UnityEngine.InputSystem.Mouse.current;
        bool clickedDoor = depth > -2.25f && depth < 0f &&
            Vector3.Dot(desktopCamera.transform.forward, transform.forward) > .7f &&
            mouse != null && mouse.leftButton.wasPressedThisFrame;
        if (pushedAcross || clickedDoor)
            TryPreviewPush();
    }
#endif
}
