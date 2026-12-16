using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

[DisallowMultipleComponent]
public sealed class SolarDialPiece : MonoBehaviour
{
    [SerializeField] private SolarDialPuzzle puzzle;
    [SerializeField] private Transform slot;
    [SerializeField] private XRGrabInteractable grab;
    [SerializeField] private GameObject outline;

    private Pose pickup;
    public bool Installed { get; private set; }

    public void Configure(SolarDialPuzzle owner, Transform target, XRGrabInteractable interaction, GameObject guide)
    {
        puzzle = owner;
        slot = target;
        grab = interaction;
        outline = guide;
    }

    private void Awake()
    {
        pickup = new Pose(transform.position, transform.rotation);
        // Keep the collider available to the staff ray, but remove bare-hand selection.
        grab.enabled = false;
    }

    internal bool TryTakeWithStaff()
    {
        if (Installed) return false;
        SetColliders(false);
        return true;
    }

    internal bool TryPlaceWithStaff(Ray ray, float reach)
    {
        Vector3 offset = slot.position - ray.origin;
        float distance = Vector3.Dot(offset,ray.direction);
        if (distance <= 0 || distance > reach ||
            (ray.GetPoint(distance) - slot.position).sqrMagnitude > .40f*.40f)
            return false;
        if (Physics.Raycast(ray,out var blocker,Mathf.Max(0,distance-.32f),
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
            return false;
        transform.SetPositionAndRotation(slot.position,slot.rotation);
        Installed = true;
        outline.SetActive(false);
        puzzle.UpdateProgress();
        return true;
    }

    internal void ReturnToRest()
    {
        if (Installed) return;
        transform.SetPositionAndRotation(pickup.position,pickup.rotation);
        SetColliders(true);
    }

    private void SetColliders(bool enabled)
    {
        foreach (var surface in GetComponentsInChildren<Collider>())
            surface.enabled = enabled;
    }
}
