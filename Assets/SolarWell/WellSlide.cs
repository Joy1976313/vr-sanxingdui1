using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

[ExecuteAlways]
public sealed class WellSlide : MonoBehaviour
{
    public const float Travel = .49f;

    [Range(-Travel,Travel)] public float displacement;
    [SerializeField] private Vector3 rest;
    [SerializeField] private Transform mirror;

    private Transform hand;
    private Vector3 startHand;
    private float startDisplacement;

    public Transform Mirror => mirror;

    public void SetRest(Vector3 value) => rest = value;

    public void Adjust(float delta) => displacement = Mathf.Clamp(displacement + delta, -Travel, Travel);

    private void Start()
    {
        if (!Application.isPlaying || !mirror) return;

        var target = new GameObject("Slide grip");
        target.SetActive(false);
        target.transform.SetParent(mirror, false);
        var grip = target.AddComponent<SphereCollider>();
        grip.radius = .43f;
        if (FindFirstObjectByType<WellOptics>())
        {
            target.SetActive(true);
            return;
        }
        var interaction = target.AddComponent<XRSimpleInteractable>();
        interaction.colliders.Add(grip);
        interaction.selectEntered.AddListener(Begin);
        interaction.selectExited.AddListener(_ => hand = null);
        target.SetActive(true);
    }

    private void Begin(SelectEnterEventArgs args)
    {
        hand = args.interactorObject.GetAttachTransform(args.interactableObject);
        startHand = transform.parent.InverseTransformPoint(hand.position);
        startDisplacement = displacement;
    }

    private void Update()
    {
        if (Application.isPlaying && hand)
        {
            float travel = transform.parent.InverseTransformPoint(hand.position).x - startHand.x;
            displacement = Mathf.Clamp(startDisplacement + travel, -Travel, Travel);
        }
        Vector3 next = rest + Vector3.right * Mathf.Clamp(displacement,-Travel,Travel);
        if ((next - transform.localPosition).sqrMagnitude > 1e-10f) transform.localPosition = next;
    }
}

