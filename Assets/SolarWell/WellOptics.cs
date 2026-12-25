using UnityEngine.UI;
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

    private int lit;
    private Canvas guide;
    private Text guideText;
    private Font guideFont;
    private float refreshAt;

    private void OnDisable()
    {
        if (guide) guide.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (guide) Destroy(guide.gameObject);
        if (guideFont) Destroy(guideFont);
    }

    private void ShowGuide(bool connected)
    {
        if (Time.unscaledTime < refreshAt) return;
        refreshAt = Time.unscaledTime + .12f;
        var cam = Camera.main;
        if (!cam) return;
        if (!guide)
        {
            guide = new GameObject("太阳井 · 调镜指引", typeof(Canvas)).GetComponent<Canvas>();
            guide.renderMode = RenderMode.WorldSpace;
            guide.GetComponent<RectTransform>().sizeDelta = new Vector2(740,106);
            var bg = guide.gameObject.AddComponent<Image>();
            bg.color = new Color(.035f,.03f,.025f,.78f);
            guideText = new GameObject("进度", typeof(Text)).GetComponent<Text>();
            guideText.transform.SetParent(guide.transform,false);
            guideText.rectTransform.sizeDelta = new Vector2(718,96);
            if (!guideFont) guideFont = Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei"},28);
            guideText.font = guideFont ? guideFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            guideText.fontSize = 28;
            guideText.alignment = TextAnchor.MiddleCenter;
            guideText.color = new Color(1,.91f,.72f);
            CampaignReturn.Caption(guide,bg,guideText);
        }
        if (guide.transform.parent != cam.transform)
        {
            guide.transform.SetParent(cam.transform,false);
            guide.transform.localPosition = new Vector3(0,-.40f,1.75f);
            guide.transform.localRotation = Quaternion.identity;
            guide.transform.localScale = Vector3.one*.00172f;
        }
        guide.gameObject.SetActive(true);
        if (connected)
        {
            guideText.text = $"井底接收台已点亮 · 保持 {requiredAlignmentSeconds:0.#} 秒\n请停止调镜，接通后自动返回神树大厅";
            return;
        }
        var selected = WellSlideInteraction.Instance ? WellSlideInteraction.Instance.Selected : null;
        int index = System.Array.IndexOf(mirrors,selected);
        bool wand = WandLink.Connected;
        string controls = wand ? "按住按钮一，左右推摇杆调镜，松开行走" : "按 F 选镜，按 Q 向左、R 向右调镜";
        if (wand && WandLink.FHeld)
        {
            if (index < 0) controls = "未锁定 · 按住按钮一，瞄准雕像或圆镜，等金圈出现";
            else {
                string direction = WellSlideInteraction.Instance.TowardCenter;
                guideText.text = $"光路 {lit}/{mirrors.Length} · 已锁定第 {index+1} 面镜子\n" +
                    (Mathf.Abs(selected.displacement) <= .015f ? "已居中 · 松开按钮一继续行走" : $"摇杆向{direction}推至中央 · 松开按钮一解除锁定");
                return;
            }
        }
        int target=lit;
        if(lit==mirrors.Length){
            for(int i=0;i<mirrors.Length;i++)
                if(Mathf.Abs(mirrors[i].displacement)>.015f){target=i;break;}
        }
        if (index>=0 && Mathf.Abs(selected.displacement)>.015f && (index==target || index<lit))
        {
            string dir = WellSlideInteraction.Instance.TowardCenter;
            controls = wand ? $"已选第 {index+1} 面 · 按住按钮一，摇杆向{dir}推至轨道中央"
                            : $"已选第 {index+1} 面 · 按 {(dir=="左"?"Q":"R")} 向{dir}调至轨道中央";
        }
        if(index>=0 && index<lit && Mathf.Abs(selected.displacement)>.015f){
            guideText.text=$"光路 {lit}/{mirrors.Length} · 先将第 {index+1} 面镜子调稳\n"+controls;
            return;
        }
        if (target==mirrors.Length)
        {
            guideText.text = "光线偏离井底接收台 · 将各镜调回轨道中央\n"+controls;
            return;
        }
        var pos=cam.transform.InverseTransformPoint(mirrors[target].Mirror.position);
        float yaw=Mathf.Atan2(pos.x,pos.z)*Mathf.Rad2Deg;
        string where=Mathf.Abs(yaw)>18 ? (yaw<0?"向左转":"向右转") :
            Mathf.Abs(pos.y)>Mathf.Max(.5f,pos.z*.32f) ? (pos.y>0?"往上看":"往下看") : "正前方";
        if(pos.magnitude>WellSlideInteraction.SelectRange) where+="，靠近";
        guideText.text=$"光路 {lit}/{mirrors.Length} · {where} · 金杖瞄准第 {target+1} 面镜子\n"+controls;
    }

    private void Start()
    {
        paths = new LineRenderer[mirrors.Length + 1];
        SetupOpticalRoute();
        if (mirrors.Length > 0)
        {
            // 每面镜开局都停在滑轨尽头（左右交替），由玩家选中后拉回接通位置
            for (int i = 0; i < mirrors.Length; i++)
                mirrors[i].displacement = (i % 2 == 0 ? 1f : -1f) * .45f;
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
        ShowGuide(connected);
        if (alignedSeconds < requiredAlignmentSeconds) return;

        completed = CampaignReturn.Begin(CampaignReturn.Artifact.Staff);
        if (completed) {
            if (guide) guide.gameObject.SetActive(false);
            WellSlideInteraction.ClearSelection();
        }
    }

    private bool TraceOpticalRoute()
    {
        lit=0;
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

            if (connected && isMirror) lit++;
            path.SetPosition(0, from);
            path.SetPosition(1, hit);
            from = hit;
            if (isMirror) direction = Vector3.Reflect(direction, normal);
        }
        return connected;
    }
}
