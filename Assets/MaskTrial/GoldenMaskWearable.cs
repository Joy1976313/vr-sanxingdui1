using UnityEngine;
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

    /// <summary>佩戴成功（One-shot）。RouteRevealZone 等系统监听此事件。</summary>
    public event System.Action OnWorn;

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
