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
        grab.selectExited.AddListener(Released);
    }

    private void OnDestroy()
    {
        if (grab) grab.selectExited.RemoveListener(Released);
    }

    private void Released(SelectExitEventArgs args)
    {
        if (!args.isCanceled) StartCoroutine(SettleAfterRelease());
    }

    private System.Collections.IEnumerator SettleAfterRelease()
    {
        yield return null;
        if (grab.isSelected || Installed) yield break;
        if (Vector3.Distance(transform.position, slot.position) <= .32f)
        {
            transform.SetPositionAndRotation(slot.position, slot.rotation);
            Installed = true;
            grab.enabled = false;
            foreach (var surface in GetComponentsInChildren<Collider>()) surface.enabled = false;
            outline.SetActive(false);
            puzzle.UpdateProgress();
            yield break;
        }
        transform.SetPositionAndRotation(pickup.position, pickup.rotation);
    }
}
