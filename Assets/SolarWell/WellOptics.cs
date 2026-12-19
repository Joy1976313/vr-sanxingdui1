using UnityEngine;
using UnityEngine.Serialization;

public sealed class WellOptics : MonoBehaviour
{
    [SerializeField] private WellSlide[] mirrors;
    [SerializeField] private Renderer[] solvedBeams;
    [SerializeField] private Material beamMaterial;

    [Header("光路命中容差")]
    [FormerlySerializedAs("segmentTolerance")]
    [SerializeField, Min(.01f)] private float mirrorHitRadius = .28f;
    [FormerlySerializedAs("receiverTolerance")]
    [SerializeField, Min(.01f)] private float receiverHitRadius = .38f;
    [FormerlySerializedAs("holdSeconds")]
    [SerializeField, Min(.01f)] private float requiredAlignmentSeconds = 1f;

    private readonly Vector3 emitter = new Vector3(2.90f, 2.42f, -6.51f);
    private readonly Vector3 receiver = new Vector3(0f, -14.40f, 0f);
    private Vector3[] targetNormals;
    private Vector3 initialDirection;
    private LineRenderer[] paths;
    private bool completed;
    private float alignedSeconds;

    private void Start()
    {
        paths = new LineRenderer[mirrors.Length + 1];
        SetupOpticalRoute();
        if (mirrors.Length > 0)
        {
            // 每面镜开局都停在滑轨尽头（左右交替），由玩家选中后拉回接通位置
            for (int i = 0; i < mirrors.Length; i++)
                mirrors[i].displacement = (i % 2 == 0 ? 1f : -1f) * .45f;
            StartCoroutine(CampaignReturn.Show("黄金权杖试炼\n用金杖瞄准镜子，按住扳机并左右推摇杆。键盘可按 F 选中、Q / R 调整。让光束依次穿过镜面接通接收台。", 5f));
        }
        beamMaterial = RuntimeMaterialAssets.BeamGold;
        foreach (var beam in solvedBeams)
            if (beam != null)
                beam.enabled = false;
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

    private void SetupOpticalRoute()
    {
        var route = new Vector3[mirrors.Length + 2];
        route[0] = emitter;
        for (int i = 0; i < mirrors.Length; i++)
            route[i + 1] = mirrors[i].Mirror.position;
        route[^1] = receiver;

        targetNormals = new Vector3[mirrors.Length + 1];
        initialDirection = (route[1] - emitter).normalized;
        for (int i = 0; i < mirrors.Length; i++)
        {
            var incoming = (route[i + 1] - route[i]).normalized;
            var outgoing = (route[i + 2] - route[i + 1]).normalized;
            // Recover the optical plane from the authored incoming and outgoing beam segments.
            targetNormals[i] = (incoming - outgoing).normalized;
        }
        targetNormals[^1] = (route[^2] - receiver).normalized;
    }

    private void LateUpdate()
    {
        bool connected = TraceOpticalRoute();
        if (completed || mirrors.Length == 0) return;

        alignedSeconds = connected ? alignedSeconds + Time.deltaTime : 0f;
        if (alignedSeconds < requiredAlignmentSeconds) return;

        completed = CampaignReturn.Begin(CampaignReturn.Artifact.Staff);
        if (completed) WellSlideInteraction.ClearSelection();
    }

    private bool TraceOpticalRoute()
    {
        Vector3 from = emitter;
        Vector3 direction = initialDirection;
        bool connected = true;
        for (int i = 0; i < paths.Length; i++)
        {
            var path = paths[i];
            path.enabled = connected;
            if (!connected) continue;

            bool isMirror = i < mirrors.Length;
            Vector3 center = isMirror ? mirrors[i].Mirror.position : receiver;
            float hitRadius = isMirror ? mirrorHitRadius : receiverHitRadius;
            Vector3 normal = targetNormals[i];
            var ray = new Ray(from, direction);
            var plane = new Plane(normal, center);
            bool reachesPlane = plane.Raycast(ray, out float distance);
            Vector3 hit = reachesPlane ? ray.GetPoint(distance) : ray.GetPoint(Vector3.Distance(from, center));
            connected = reachesPlane && (hit - center).sqrMagnitude <= hitRadius * hitRadius;

            path.SetPosition(0, from);
            path.SetPosition(1, hit);
            from = hit;
            if (isMirror) direction = Vector3.Reflect(direction, normal);
        }
        return connected;
    }
}
