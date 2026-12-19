using UnityEngine;

public sealed class WellOptics : MonoBehaviour
{
    [SerializeField] private WellSlide[] mirrors;
    [SerializeField] private Renderer[] solvedBeams;
    [SerializeField] private Material beamMaterial;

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
        // 场景内配置的 beam 材质用的是内置管线 shader（URP 下渲染成粉紫），运行时统一换成 URP/Unlit
        if (beamMaterial == null || beamMaterial.shader == null ||
            beamMaterial.shader.name != "Universal Render Pipeline/Unlit")
            beamMaterial = MakeBeamMaterial(new Color(1.4f, 1.05f, .55f));
        foreach (var beam in solvedBeams)
            if (beam != null && (beam.sharedMaterial == null ||
                beam.sharedMaterial.shader == null || beam.sharedMaterial.shader.name != "Universal Render Pipeline/Unlit"))
                beam.sharedMaterial = MakeBeamMaterial(new Color(1.6f, 1.1f, .4f));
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

    private static Material MakeBeamMaterial(Color color)
    {
        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) return null;
        var material = new Material(shader);
        material.SetColor("_BaseColor", color);
        return material;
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
            CheckCompletion(true);
            return;
        }

        Vector3 from = emitter;
        bool connected = true;
        for (int i = 0; i < paths.Length; i++)
        {
            var path = paths[i];
            path.enabled = connected;
            if (!connected) continue;

            Vector3 nominalFrom = i == 0 ? emitter : rest[i - 1];
            Vector3 nominalTo = i < mirrors.Length ? rest[i] : receiver;
            Vector3 axis = (nominalTo - nominalFrom).normalized;
            Vector3 next = i < mirrors.Length ? mirrors[i].Mirror.position : receiver;
            float reach = Vector3.Dot(next - from, axis);
            Vector3 projected = from + axis * reach;
            connected = (next - projected).sqrMagnitude < .23f * .23f;
            path.SetPosition(0, from);
            path.SetPosition(1, connected ? next : projected + axis * .45f);
            from = next;
        }
        CheckCompletion(connected);
    }

    private void CheckCompletion(bool connected)
    {
        if (!adjustedAtStart) return;
        alignedSeconds = connected ? alignedSeconds + Time.deltaTime : 0f;
        bool centered = true;
        foreach (var slide in mirrors) centered &= Mathf.Abs(slide.displacement) < .14f;
        if (alignedSeconds >= 1.0f && centered)
        {
            adjustedAtStart = false;
            WellSlideInteraction.ClearSelection();
            CampaignReturn.Begin(CampaignReturn.Artifact.Staff);
        }
    }
}
