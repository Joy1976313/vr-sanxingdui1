using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

[RequireComponent(typeof(XRGrabInteractable))]
public sealed class GoldenMaskWearable : MonoBehaviour
{
    [SerializeField] private GameObject revealedRoute;
    [SerializeField] private GameObject instruction;
    private XRGrabInteractable grab;
    private Rigidbody body;
    private Vector3 restPosition;
    private Quaternion restRotation;
    private bool equipped;

    private void Awake()
    {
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
    }

    private void TryWear(SelectExitEventArgs args)
    {
        var camera = Camera.main;
        if (args.isCanceled || equipped || camera == null) return;
        Vector3 relative = camera.transform.InverseTransformPoint(transform.position);
        if (relative.z < .06f || relative.z > .42f || Mathf.Abs(relative.x) > .23f || Mathf.Abs(relative.y) > .25f)
            return;

        equipped = true;
        revealedRoute.SetActive(true);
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
    }
}
