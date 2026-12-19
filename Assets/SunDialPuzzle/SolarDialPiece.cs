using UnityEngine;
using Unity.XR.CoreUtils;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

[DisallowMultipleComponent]
public sealed class SolarDialPiece : MonoBehaviour
{
    [SerializeField] private SolarDialPuzzle puzzle;
    [SerializeField] private Transform slot;
    [SerializeField] private XRGrabInteractable grab;
    [SerializeField] private GameObject outline;

    private const float SlotAimRadius = .60f;
    private Pose pickup;
    private Renderer slotVisual;
    private int colliderRequest;
    public bool Installed { get; private set; }

    public void Configure(SolarDialPuzzle owner, Transform target, XRGrabInteractable interaction, GameObject guide)
    {
        puzzle = owner;
        slot = target;
        grab = interaction;
        outline = guide;
        slotVisual = guide ? guide.GetComponentInChildren<Renderer>() : null;
    }

    private void Awake()
    {
        pickup = new Pose(transform.position, transform.rotation);
        if (outline) slotVisual = outline.GetComponentInChildren<Renderer>();
        // Keep the collider available to the staff ray, but remove bare-hand selection.
        grab.enabled = false;
        FitCollidersToVisual();
    }

    // 碰撞体贴合碎片自身的可见网格（美术原配的是约 5.2m 的巨型盒，把玩家整片挡死，
    // 归位时还会把玩家顶飞）。不能删也不能改 Trigger：金杖吸取碎片靠实体碰撞体被射线命中
    // （CampaignTool.Use 的 QueryTriggerInteraction.Ignore）。凹槽 Transform 没有体积，
    // 所以以碎片 MeshRenderer 包围盒为基准，外扩 6cm。
    private void FitCollidersToVisual()
    {
        var visual = VisualBounds();
        if (visual.size == Vector3.zero) return;
        var worldSize = visual.size + new Vector3(0.06f, 0.06f, 0.06f);
        foreach (var box in GetComponentsInChildren<BoxCollider>())
        {
            var lossy = box.transform.lossyScale;
            box.size = new Vector3(
                worldSize.x / Mathf.Max(1e-4f, Mathf.Abs(lossy.x)),
                worldSize.y / Mathf.Max(1e-4f, Mathf.Abs(lossy.y)),
                worldSize.z / Mathf.Max(1e-4f, Mathf.Abs(lossy.z)));
            box.center = box.transform.InverseTransformPoint(visual.center);
        }
    }

    // 碎片本体的渲染包围盒。排除引导轮廓（outline 在凹槽一侧，会把包围盒拉到盘面去）
    // 和离碎片根太远的网格。
    private Bounds VisualBounds()
    {
        Bounds bounds = default;
        bool has = false;
        foreach (var r in GetComponentsInChildren<MeshRenderer>())
        {
            if (outline != null && r.transform.IsChildOf(outline.transform)) continue;
            if ((r.bounds.center - transform.position).sqrMagnitude > 2f * 2f) continue;
            if (!has) { bounds = r.bounds; has = true; }
            else bounds.Encapsulate(r.bounds);
        }
        return has ? bounds : new Bounds(transform.position, Vector3.zero);
    }

    internal bool TryTakeWithStaff()
    {
        if (Installed) return false;
        colliderRequest++;            // 作废"延迟恢复碰撞体"的等待
        SetColliders(false);
        return true;
    }

    internal bool CanPlaceWithStaff(Ray ray, float reach)
    {
        Vector3 target = slotVisual ? slotVisual.bounds.center : slot.position;
        Vector3 offset = target - ray.origin;
        float distance = Vector3.Dot(offset, ray.direction);
        if (distance <= 0f || offset.sqrMagnitude > reach * reach ||
            (ray.GetPoint(distance) - target).sqrMagnitude > SlotAimRadius * SlotAimRadius)
            return false;

        // The guide sits in the wall relief. Allow the relief's shallow front face.
        if (Physics.Raycast(ray.origin, offset.normalized, Mathf.Max(0f, offset.magnitude - .65f),
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return false;
        return true;
    }

    internal bool TryPlaceWithStaff(Ray ray, float reach)
    {
        if (!CanPlaceWithStaff(ray, reach)) return false;
        transform.SetPositionAndRotation(slot.position,slot.rotation);
        Installed = true;
        outline.SetActive(false);
        puzzle.UpdateProgress();
        return true;
    }

    internal void ShowPlacementHint(bool ready = false) => puzzle.ShowPlacementHint(ready);

    internal void ReturnToRest()
    {
        if (Installed) return;
        transform.SetPositionAndRotation(pickup.position,pickup.rotation);
        puzzle.UpdateProgress();
        colliderRequest++;
        StartCoroutine(EnableCollidersWhenPlayerClear(colliderRequest));
    }

    // 归位点悬空，玩家若正站在它的碰撞体里，立即启用会把角色物理顶上天——
    // 等玩家离开再启用；最多等 2 秒兜底恢复，避免碎片永久失效。
    private System.Collections.IEnumerator EnableCollidersWhenPlayerClear(int request)
    {
        for (int i = 0; i < 20; i++)
        {
            if (colliderRequest != request) yield break;   // 已被再次拿起/重置
            if (!PlayerOverlapsVisual())
            {
                SetColliders(true);
                yield break;
            }
            yield return new WaitForSeconds(0.1f);
        }
        SetColliders(true);
    }

    private bool PlayerOverlapsVisual()
    {
        var origin = FindFirstObjectByType<XROrigin>();
        if (origin == null) return false;
        var cc = origin.Origin.GetComponent<CharacterController>();
        var root = origin.Origin.transform.position;
        var center = root + Vector3.up * (cc != null ? cc.height * 0.5f : 0.9f);
        var size = cc != null
            ? new Vector3(cc.radius * 2.4f, cc.height + 0.2f, cc.radius * 2.4f)
            : new Vector3(1f, 1.8f, 1f);
        var player = new Bounds(center, size);
        foreach (var col in GetComponentsInChildren<Collider>())
            if (col.enabled && col.bounds.Intersects(player)) return true;
        return false;
    }

    private void SetColliders(bool enabled)
    {
        foreach (var surface in GetComponentsInChildren<Collider>())
            surface.enabled = enabled;
    }
}
