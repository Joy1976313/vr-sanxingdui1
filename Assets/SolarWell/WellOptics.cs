using UnityEngine;

public sealed class WellOptics : MonoBehaviour
{
    [SerializeField] private WellSlide[] mirrors;
    [SerializeField] private Renderer[] solvedBeams;
    [SerializeField] private Material beamMaterial;

    [Header("通关判定(只判光线连到接收点)")]
    [SerializeField, Tooltip("每段光线偏离到下一镜/接收点的最大横向误差(米)")]
    private float segmentTolerance = .23f;
    [SerializeField, Tooltip("光线终点距接收点的最大距离(米)")]
    private float receiverTolerance = .45f;
    [SerializeField, Tooltip("光路连续接通保持多少秒算通关")]
    private float holdSeconds = 1.0f;

    private readonly Vector3 emitter = new Vector3(2.90f, 2.42f, -6.51f);
    private readonly Vector3 receiver = new Vector3(0f, -14.40f, 0f);
    private Vector3[] rest;
    private LineRenderer[] paths;
    private bool preview;
    private bool adjustedAtStart;
    private float alignedSeconds;

    private void Start()
    {
        rest = new Vector3[mirrors.Length];
        paths = new LineRenderer[mirrors.Length + 1];
        for (int i = 0; i < mirrors.Length; i++)
            rest[i] = mirrors[i].Mirror.position;
        if (mirrors.Length > 0)
        {
            // 每面镜开局都停在滑轨尽头（左右交替），由玩家选中后拉回接通位置
            for (int i = 0; i < mirrors.Length; i++)
                mirrors[i].displacement = (i % 2 == 0 ? 1f : -1f) * .45f;
            adjustedAtStart = true;
            StartCoroutine(CampaignReturn.Show("黄金权杖试炼\n金杖瞄准滑轨按 F 选中，Q 左移 / R 右移（手柄：按住扳机推摇杆），把光线接到接收台。", 5f));
        }
        // Both the adjustable and solved beams use the same shader and color.
        beamMaterial = RuntimeMaterialAssets.BeamGold;
        foreach (var beam in solvedBeams)
            if (beam != null)
                beam.sharedMaterial = beamMaterial;
        for (int i = 0; i < paths.Length; i++)
        {
            var line = new GameObject($"Adjustable beam {i + 1}").AddComponent<LineRenderer>();
            line.transform.SetParent(transform, false);
            line.sharedMaterial = beamMaterial;
            line.startWidth = .033f;
            line.endWidth = .024f;
            line.positionCount = 2;
            line.enabled = false;
            paths[i] = line;
        }
        if (GetComponent<WellSlideInteraction>() == null)
            gameObject.AddComponent<WellSlideInteraction>().Setup(mirrors);
    }

    private void LateUpdate()
    {
        bool adjusted = false;
        foreach (var slide in mirrors)
            adjusted |= Mathf.Abs(slide.displacement) > .005f;
        if (preview != adjusted)
        {
            preview = adjusted;
            foreach (var beam in solvedBeams)
                beam.enabled = !preview;
            if (!preview)
                foreach (var path in paths) path.enabled = false;
        }

        if (!preview)
        {
            // 所有镜都在标称位：按同一套几何重新算一遍(标称镜位下应天然连通并命中接收点)
            bool nominalConnected = true;
            Vector3 nominal = emitter;
            for (int i = 0; i < mirrors.Length && nominalConnected; i++)
            {
                Vector3 target = mirrors[i].Mirror.position;
                Vector3 axis = (target - nominal).normalized;
                Vector3 hit = nominal + axis * Mathf.Max(0f, Vector3.Dot(target - nominal, axis));
                nominalConnected = (target - hit).sqrMagnitude < segmentTolerance * segmentTolerance;
                nominal = target;
            }
            if (nominalConnected)
            {
                Vector3 axis = (receiver - nominal).normalized;
                Vector3 hit = nominal + axis * Mathf.Max(0f, Vector3.Dot(receiver - nominal, axis));
                nominalConnected = ReceiverHit(hit);
            }
            CheckCompletion(nominalConnected);
            return;
        }

        Vector3 from = emitter;
        bool connected = true;
        for (int i = 0; i < paths.Length; i++)
        {
            var path = paths[i];
            path.enabled = connected;
            if (!connected) continue;

            // 标称轴：从上一节点指向下一节点的理想光路方向
            Vector3 nominalFrom = i == 0 ? emitter : rest[i - 1];
            Vector3 nominalTo = i < mirrors.Length ? rest[i] : receiver;
            Vector3 axis = (nominalTo - nominalFrom).normalized;
            Vector3 next = i < mirrors.Length ? mirrors[i].Mirror.position : receiver;

            // 从 from 沿轴打过去的垂足; 它离目标点(next)够近才算接上
            float reach = Vector3.Dot(next - from, axis);
            Vector3 projected = from + axis * reach;
            bool isLast = i == mirrors.Length;
            // 最后一段只认"落点命中接收点": 用接收点容差, 不被前一镜的横向偏差松紧耦合
            connected = isLast
                ? ReceiverHit(projected)
                : (next - projected).sqrMagnitude < segmentTolerance * segmentTolerance;

            path.SetPosition(0, from);
            path.SetPosition(1, connected ? next : projected + axis * .45f);
            from = next;
        }
        CheckCompletion(connected);
    }

    /// <summary>光线终点是否落在接收点(太阳印)附近。</summary>
    private bool ReceiverHit(Vector3 end) => (end - receiver).sqrMagnitude < receiverTolerance * receiverTolerance;

    private void CheckCompletion(bool connected)
    {
        if (!adjustedAtStart) return;
        alignedSeconds = connected ? alignedSeconds + Time.deltaTime : 0f;
        if (alignedSeconds >= holdSeconds)
        {
            adjustedAtStart = false;
            WellSlideInteraction.ClearSelection();
            CampaignReturn.Begin(CampaignReturn.Artifact.Staff);
        }
    }
}
