using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.XR;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>A scene artifact that can be operated with an XR grip or the desktop controls.</summary>
public sealed class CampaignTool : MonoBehaviour
{
    private const float StaffReach = 12f;
    private const float FragmentAimRadius = .18f;

    private XRGrabInteractable grab;
    private Collider pickupCollider;
    private Vector3 homePosition;
    private Quaternion homeRotation;
    private Camera carriedBy;
    private bool isStaff;
    private bool previousUse;
    private bool pickupArmed;
    private SolarDialPiece fragment;
    private float carryDistance;
    private Vector3 displayScale;
    private LineRenderer beam;
    private Material beamMaterial;

    public bool InHand => carriedBy || (grab && grab.isSelected);
    public bool IsStaff => isStaff;

    public static CampaignTool AddTo(GameObject model, bool staff)
    {
        if (!model) return null;
        if (model.TryGetComponent<CampaignTool>(out var existing)) return existing;
        var tool = model.AddComponent<CampaignTool>();
        tool.Initialize(staff);
        return tool;
    }

    private void Initialize(bool staff)
    {
        isStaff = staff;
        displayScale = transform.localScale;
        homePosition = transform.position;
        homeRotation = transform.rotation;
        var bounds = new Bounds();
        bool first = true;
        foreach (var visual in GetComponentsInChildren<MeshRenderer>())
        {
            foreach (var corner in BoundsCorners(visual.localBounds))
            {
                var local = transform.InverseTransformPoint(visual.transform.TransformPoint(corner));
                if (first) { bounds = new Bounds(local, Vector3.zero); first = false; }
                else bounds.Encapsulate(local);
            }
        }

        var box = gameObject.AddComponent<BoxCollider>();
        box.center = bounds.center;
        // Imported model roots can have large scales. Specify the minimum pickup size in world metres.
        Vector3 scale = transform.lossyScale;
        var minimum = new Vector3(.19f / Mathf.Max(.001f, Mathf.Abs(scale.x)),
            .16f / Mathf.Max(.001f, Mathf.Abs(scale.y)),
            .19f / Mathf.Max(.001f, Mathf.Abs(scale.z)));
        box.size = Vector3.Max(bounds.size, minimum);
        pickupCollider = box;
        var body = gameObject.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;

        var handle = new GameObject("Artifact grip").transform;
        handle.SetParent(transform, false);
        handle.localPosition = bounds.center;
        if (staff) handle.localRotation = Quaternion.Euler(-90,0,0);
        grab = gameObject.AddComponent<XRGrabInteractable>();
        grab.attachTransform = handle;
        grab.useDynamicAttach = false;
        grab.throwOnDetach = false;
        grab.movementType = XRBaseInteractable.MovementType.Kinematic;
        if (staff)
        {
            beam = new GameObject("杖尖引导光").AddComponent<LineRenderer>();
            beam.transform.SetParent(transform,false);
            beamMaterial = RuntimeMaterialAssets.BeamGold;   // 导入资产（运行时现建 URP 材质会粉紫）
            beam.sharedMaterial = beamMaterial;
            beam.startWidth = .013f;
            beam.endWidth = .002f;
            beam.positionCount = 2;
            beam.enabled = false;
        }

        grab.selectEntered.AddListener(_ => { if (!isStaff) transform.localScale = displayScale*.48f; });
        grab.selectExited.AddListener(_ => { if (!isStaff && !carriedBy) transform.localScale = displayScale; });
    }

    private static System.Collections.Generic.IEnumerable<Vector3> BoundsCorners(Bounds bounds)
    {
        for (int x=-1; x<=1; x+=2)
        for (int y=-1; y<=1; y+=2)
        for (int z=-1; z<=1; z+=2)
            yield return bounds.center+Vector3.Scale(bounds.extents,new Vector3(x,y,z));
    }

    private void Update()
    {
        var camera = Camera.main;
        var keyboard = Keyboard.current;
        bool pickupHeld = keyboard?.eKey.isPressed == true;
        if (!pickupHeld) pickupArmed = true;
        if (pickupHeld && pickupArmed)
        {
            pickupArmed = false;
            if (camera && Vector3.Distance(camera.transform.position, pickupCollider.bounds.center) < 2.8f)
                TryPickUp(camera);
        }

        if (!InHand)
        {
            if (beam) beam.enabled = false;
            if (fragment) ReturnFragment();
            previousUse = false;
            if (transform.position.y < homePosition.y - 2f)
                transform.SetPositionAndRotation(homePosition,homeRotation);
            return;
        }

        if (carriedBy)
        {
            var eye = carriedBy.transform;
            if (isStaff) return; // The camera pose is final in LateUpdate.
            else
                transform.SetPositionAndRotation(eye.TransformPoint(new Vector3(.43f,-.43f,.92f)),
                    eye.rotation * Quaternion.Euler(0,-23f,0));
        }

        if (isStaff) UpdateStaff();
    }

    void LateUpdate()
    {
        if (!isStaff || !carriedBy) return;
        CheckPickupCenter();
        PlaceStaff(carriedBy.transform, WandLink.StaffDirection(carriedBy.transform));
        UpdateStaff();
    }

    // Sample depth once. A constant rotation preserves wrist angles while the player turns.
    internal static Quaternion CenterOffset(Transform eye)
    {
        float depth=3f;
        if(Physics.Raycast(eye.position,eye.forward,out var hit,StaffReach,
            Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore) && hit.distance>1.05f)
            depth=hit.distance;
        return Quaternion.FromToRotation(Vector3.forward,Vector3.forward*depth-GripOffset);
    }

    bool staffWasReady;
    float settleAfter, stableSince;
    Quaternion stablePose;
    int centerVersion;

    void CheckPickupCenter()
    {
        if(!WandLink.ReadPose(out var pose)){
            if(!WandLink.AimValid)staffWasReady=false;
            stableSince=-1f;
            return;
        }
        float now=Time.unscaledTime;
        if(!staffWasReady){
            staffWasReady=true;
            centerVersion=WandLink.CenterVersion;
            settleAfter=now+.65f;
            stableSince=-1f;
            StartCoroutine(CampaignReturn.Show("请把手柄指向正前方，握稳片刻自动归中",2f));
        }
        if(settleAfter<0 || centerVersion!=WandLink.CenterVersion || now<settleAfter)return;
        if(now>settleAfter+4f){
            settleAfter=-1f;
            StartCoroutine(CampaignReturn.Show("请指向正前方，按 Ctrl+F6 归中",2f));
            return;
        }
        if(stableSince<0 || Quaternion.Angle(stablePose,pose)>2f){
            stableSince=now;
            stablePose=pose;
        }else if(now-stableSince>=.35f){
            settleAfter=-1f;
            WandLink.ZeroStaff(carriedBy);
        }
    }


    const float TipHeight = 1.43f;
    const float GripHeight = .90f;
    static readonly Vector3 GripOffset = new Vector3(.20f,-.19f,.44f);

    internal static Ray StaffRay(Transform eye, Vector3 aim, bool wrist)
    {
        var grip = eye.position + eye.rotation * GripOffset;
        if (wrist) return new Ray(grip,aim);
        // Preserve mouse/keyboard aiming at the centre of the visible surface.
        var gaze = new Ray(eye.position + aim*.15f, aim);
        var point = Physics.Raycast(gaze,out var hit,StaffReach,Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore) && hit.distance>.45f ? hit.point : eye.position+aim*3f;
        return new Ray(grip,point-grip);
    }

    internal void PlaceStaff(Transform eye, Vector3 aim)
    {
        var ray=StaffRay(eye,aim,WandLink.AimValid);
        var rollReference = Mathf.Abs(Vector3.Dot(ray.direction,eye.up)) > .9999f ? eye.forward : eye.up;
        var rotation=Quaternion.LookRotation(ray.direction,rollReference)*Quaternion.Euler(90f,0f,0f);
        transform.SetPositionAndRotation(ray.origin-ray.direction*GripHeight,rotation);
    }

    void UpdateStaff()
    {
        var tip=transform.position+transform.up*TipHeight;
        var ray=new Ray(carriedBy ? transform.position+transform.up*GripHeight : tip, transform.up);
        beam.enabled=true;
        beam.SetPosition(0,tip);
        bool hitSurface = Physics.Raycast(ray,out var surface,StaffReach,
            Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
        Vector3 beamEnd = hitSurface ? surface.point : ray.GetPoint(StaffReach);
        bool use = Keyboard.current?.fKey.isPressed == true || (!carriedBy && WandLink.FHeld) || TriggerHeld();
        Vector3 inkPoint = default;
        bool drawing = !fragment && SolarWellExit.ActiveDrawingDoor is { } drawingDoor &&
            drawingDoor.TraceWithStaff(ray, use || (carriedBy && WandLink.EHeld), out inkPoint);
        if (drawing) beamEnd = inkPoint;
        // Stop the visible line at the tip if the surface is closer than the tip.
        beam.SetPosition(1, Vector3.Dot(beamEnd-tip,ray.direction)>0f ? beamEnd : tip);
        if (fragment)
        {
            fragment.transform.position = ray.GetPoint(carryDistance);
        }

        if (!drawing && use && !previousUse) Use(ray);
        previousUse = use;
    }

    private static bool TriggerHeld()
    {
        foreach (var device in InputSystem.devices)
            if (device is XRController && device.TryGetChildControl<ButtonControl>("triggerPressed")?.isPressed == true)
                return true;
        return false;
    }

    internal bool Use(Ray ray)
    {
        if (!isStaff || !InHand) return false;
        if (fragment)
        {
            if (!fragment.TryPlaceWithStaff(ray, StaffReach))
            {
                return false;
            }
            fragment = null;
            return true;
        }

        // 太阳井：F=选中/取消滑镜（球形判定，不依赖碰撞体），选中后 Q/R 或按钮一+摇杆拉动
        if (WellSlideInteraction.Instance != null)
        {
            WellSlideInteraction.Instance.HandleUse(ray);
            return true;
        }

        if (TryTakeFragment(ray)) return true;
        if (!Physics.Raycast(ray,out var hit,StaffReach,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
            return false;
        if (hit.collider.GetComponentInParent<SolarWellExit>() is SolarWellExit door)
        {
            door.OpenAfterDrawing();
            return true;
        }
        return false;
    }

    internal static bool TryUsePuzzleTrigger(Camera view)
    {
        var staff = System.Array.Find(FindObjectsByType<CampaignTool>(FindObjectsSortMode.None),
            tool => tool.isStaff && tool.carriedBy == view);
        if (!staff) return false;

        var eye = view.transform;
        var direction = WandLink.StaffDirection(eye);
        var ray = StaffRay(eye,direction,WandLink.AimValid);
        if (WellSlideInteraction.Instance is { } slideInteraction)
        {
            var viewRay = new Ray(eye.position + eye.forward * .15f, eye.forward);
            return slideInteraction.BeginWandAdjustment(ray, viewRay);
        }
        if (staff.fragment)
        {
            staff.Use(ray);
            return true;
        }
        return staff.TryTakeFragment(ray);
    }

    private bool TryTakeFragment(Ray ray)
    {
        if (Physics.Raycast(ray, out var exact, StaffReach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
            TryTakeFragment(exact.collider.GetComponentInParent<SolarDialPiece>(), exact.distance)) return true;

        SolarDialPiece nearest = null;
        float nearestDistance = StaffReach;
        foreach (var hit in Physics.SphereCastAll(ray, FragmentAimRadius, StaffReach,
                     Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.distance >= nearestDistance) continue;
            var piece = hit.collider.GetComponentInParent<SolarDialPiece>();
            if (!piece || piece.Installed) continue;
            if (Physics.Linecast(ray.origin, hit.point, out var surface, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore) && surface.collider.GetComponentInParent<SolarDialPiece>() != piece)
                continue;
            nearest = piece;
            nearestDistance = hit.distance;
        }
        return TryTakeFragment(nearest, nearestDistance);
    }

    private bool TryTakeFragment(SolarDialPiece piece, float distance)
    {
        if (!piece || !piece.TryTakeWithStaff()) return false;
        fragment = piece;
        carryDistance = Mathf.Clamp(distance, 1.4f, 4f);
        piece.ShowStaffHint();
        return true;
    }

    private void ReturnFragment()
    {
        fragment.ReturnToRest();
        fragment = null;
    }

    internal bool TryPickUp(Camera view)
    {
        if (!isActiveAndEnabled || InHand || !view) return false;
        CarryWithCamera(view);
        return true;
    }

    private void CarryWithCamera(Camera view)
    {
        if(isStaff && carriedBy!=view)staffWasReady=false;
        carriedBy = view;
        grab.enabled = false;
        pickupCollider.enabled = false;
        if (!isStaff) transform.localScale = displayScale*.48f;
    }

    private void OnDestroy()
    {
        // 光束材质可能是 Resources 导入资产（不能销毁），只有 fallback 现建实例才回收
        if (beamMaterial && (beamMaterial.hideFlags & HideFlags.HideAndDontSave) != 0)
            Destroy(beamMaterial);
    }

    internal void TransferTo(Scene destination)
    {
        if (fragment) ReturnFragment();
        // Detach from the display stand before unloading its scene.
        transform.SetParent(null,true);
        SceneManager.MoveGameObjectToScene(gameObject,destination);
        homePosition = transform.position;
        homeRotation = transform.rotation;
    }

    internal void EquipAfterTransfer(Camera view)
    {
        if (view) CarryWithCamera(view);
    }

    // 跳关直入太阳井等场景时调用：场景里没有金杖（正常流程金杖只存在于 Temple_XR，
    // 由 SolarWellExit.TransferTo 带过去），补发一支并立即装到手上；已有金杖则直接装手。
    // 优先级：场景预置金杖（场景序列化物体，渲染路径与房间一致）> 调试占位杖。
    public static CampaignTool DebugEnsureEquippedStaff()
    {
        var camera = Camera.main;
        foreach (var tool in FindObjectsByType<CampaignTool>(FindObjectsSortMode.None))
        {
            if (!tool.IsStaff) continue;
            if (camera) tool.EquipAfterTransfer(camera);
            return tool;
        }

        GameObject sceneStaff = GameObject.Find("Gold staff \u00B7 1.42 m")
                              ?? GameObject.Find("Gold staff \u00B7 1.42 m (备用)");
        if (sceneStaff != null && sceneStaff.GetComponentInChildren<MeshRenderer>() != null)
        {
            var preset = AddTo(sceneStaff, true);
            if (camera) preset.EquipAfterTransfer(camera);
            Debug.Log("[金杖] 已装手场景预置金杖（SolarWell 场景内容）");
            return preset;
        }

        var staff = AddTo(BuildDebugStaff(), true);
        if (camera) staff.EquipAfterTransfer(camera);
        else Debug.LogWarning("[金杖] 场景中没有主相机，金杖已生成但未装手（靠近后按 E 拾取）");
        Debug.Log("[金杖] 跳关补发调试金杖");
        return staff;
    }

    private static GameObject BuildDebugStaff()
    {
        var gold = RuntimeMaterialAssets.DebugStaffGold;   // 导入资产（运行时现建 URP 材质会粉紫）
        var staff = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        staff.name = "Gold staff · 1.42 m (调试)";
        Object.Destroy(staff.GetComponent<Collider>());   // 只留 CampaignTool 自建的拾取盒
        staff.transform.localScale = new Vector3(.05f, .71f, .05f);   // 杖身高 1.42m
        var wheel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        wheel.name = "Sun wheel (调试)";
        Object.Destroy(wheel.GetComponent<Collider>());
        wheel.transform.SetParent(staff.transform, false);
        wheel.transform.localPosition = new Vector3(0f, 1f, 0f);   // 杖顶太阳轮盘
        wheel.transform.localScale = new Vector3(4.4f, .02f, 4.4f);
        foreach (var renderer in staff.GetComponentsInChildren<MeshRenderer>())
            renderer.sharedMaterial = gold;
        return staff;
    }
}
