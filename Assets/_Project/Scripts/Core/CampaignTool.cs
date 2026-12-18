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
            foreach (var corner in BoundsCorners(visual.bounds))
            {
                var local = transform.InverseTransformPoint(corner);
                if (first) { bounds = new Bounds(local, Vector3.zero); first = false; }
                else bounds.Encapsulate(local);
            }
        }

        var box = gameObject.AddComponent<BoxCollider>();
        box.center = bounds.center;
        box.size = Vector3.Max(bounds.size, new Vector3(.19f,.16f,.19f));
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
            beamMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            beamMaterial.SetColor("_BaseColor",new Color(1.8f,.95f,.20f));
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
        bool pickupHeld = keyboard?.eKey.isPressed == true || WandLink.EHeld;   // 手柄扳机 = E 等效
        if (!pickupHeld) pickupArmed = true;
        if (pickupHeld && pickupArmed)
        {
            pickupArmed = false;
            if (camera && !InHand && Vector3.Distance(camera.transform.position,pickupCollider.bounds.center) < 2.8f)
                CarryWithCamera(camera);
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
            if (isStaff)
                transform.SetPositionAndRotation(eye.TransformPoint(new Vector3(.28f,-.29f,-.31f)),
                    eye.rotation * Quaternion.Euler(90f,0f,0f));
            else
                transform.SetPositionAndRotation(eye.TransformPoint(new Vector3(.43f,-.43f,.92f)),
                    eye.rotation * Quaternion.Euler(0,-23f,0));
        }

        if (!isStaff) return;
        Vector3 origin = transform.position + transform.up * 1.43f;
        Vector3 aim = transform.up;
        if (carriedBy)
        {
            // 手柄在线时金杖指向跟随 BMI270（"枝头指向"），否则沿视线
            aim = WandLink.AimValid ? WandLink.AimDirection : carriedBy.transform.forward;
            origin = carriedBy.transform.position + aim*.15f;
        }
        var ray = new Ray(origin,aim);
        beam.enabled = true;
        beam.SetPosition(0,transform.position + transform.up * 1.43f);
        bool hitSurface = Physics.Raycast(ray,out var surface,StaffReach,
            Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
        beam.SetPosition(1,hitSurface ? surface.point : ray.GetPoint(StaffReach));
        if (fragment)
            fragment.transform.position = ray.GetPoint(carryDistance);

        bool use = keyboard?.fKey.isPressed == true || TriggerHeld();
        if (use && !previousUse) Use(ray);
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
            var held = fragment;
            fragment = null;
            if (held.TryPlaceWithStaff(ray,StaffReach)) return true;
            held.ReturnToRest();
            return false;
        }

        if (!Physics.Raycast(ray,out var hit,StaffReach,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
            return false;
        if (hit.collider.GetComponentInParent<SolarDialPiece>() is SolarDialPiece piece && piece.TryTakeWithStaff())
        {
            fragment = piece;
            carryDistance = Mathf.Clamp(hit.distance,1.4f,4f);
            return true;
        }
        if (hit.collider.GetComponentInParent<WellSlide>() is WellSlide slide)
        {
            slide.Adjust(Mathf.MoveTowards(slide.displacement,0,.10f)-slide.displacement);
            return true;
        }
        if (hit.collider.GetComponentInParent<SolarWellExit>() is SolarWellExit door)
        {
            door.OpenAfterDrawing();
            return true;
        }
        return false;
    }

    private void ReturnFragment()
    {
        fragment.ReturnToRest();
        fragment = null;
    }

    private void CarryWithCamera(Camera view)
    {
        carriedBy = view;
        grab.enabled = false;
        pickupCollider.enabled = false;
        if (!isStaff) transform.localScale = displayScale*.48f;
    }

    private void OnDestroy()
    {
        if (beamMaterial) Destroy(beamMaterial);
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
}



