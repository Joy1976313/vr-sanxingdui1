using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 神树任务对话（RingCave 大场景版）：
/// - 触发：玩家进入半径 34m 的圆（覆盖内环水边一圈）自动播放
/// - 字幕：世界空间面板，宽 6m / 字号 48，对话期间始终悬浮在玩家前方 12m
/// - 首次对话授予主线任务（GameProgress.TasksGiven），重复靠近显示进度提示
/// 中文字体用系统微软雅黑（动态 OS 字体）。
/// </summary>
[AddComponentMenu("三星堆/神树对话")]
public class TreeDialogue : MonoBehaviour
{
    [Header("首次对话内容")]
    [SerializeField] private string[] introLines =
    {
        "……三千年的沉眠，终于又有人推开了那扇青铜之门……",
        "旅人，我是青铜神树，古蜀的通天之木。",
        "三件圣物遗落在三重迷障之中——纵目面具、黄金权杖、还有神鸟。",
        "取回它们，唤醒我沉睡的枝叶，我将以神力护你归途。",
        "去吧，推开那三扇青铜之门。"
    };

    [Header("提示语")]
    [SerializeField] private string idleLine = "圣物尚在迷障之中……推开那扇门吧。";
    [SerializeField] private string idleDoneLine = "三件圣物已归位……古蜀之光，重照人间。";

    [Header("触发")]
    [Tooltip("触发半径（米）。RingCave 版覆盖到内环水边。")]
    [SerializeField] private float triggerRadius = 34f;

    [SerializeField, Tooltip("本场景中纵目关卡入口的方向")]
    private Transform maskGate;

    [Header("字幕外观")]
    [SerializeField] private float panelWidth = 6f;      // 世界尺寸宽
    [SerializeField] private float panelHeight = 1.15f;
    [SerializeField] private int fontSize = 48;
    [Tooltip("对话期间字幕悬浮在玩家前方的距离（米）")]
    [SerializeField] private float followDistance = 12f;
    [Tooltip("字幕中心相对玩家视线的高度抬升（米）")]
    [SerializeField] private float followHeight = 1.6f;

    [Header("节奏")]
    [SerializeField] private float charSeconds = 0.14f;
    [SerializeField] private float minDuration = 2.8f;
    [SerializeField] private float fadeIn = 0.3f;

    private Canvas _canvas;
    private Text _text;
    private CanvasGroup _group;
    private Transform _cam;
    private Light _glow;
    private float _baseGlow;
    private Coroutine _playing;
    private float _idleCooldown;
    private bool _wasInside;
    private bool _maskHintShown;

    private void Awake()
    {
        BuildUI();
        var glowGo = GameObject.Find("TreeGlow");
        if (glowGo != null) { _glow = glowGo.GetComponent<Light>(); _baseGlow = _glow != null ? _glow.intensity : 0f; }
        _group.alpha = 0f;
    }

    /// <summary>运行时构建世界空间字幕面板</summary>
    private void BuildUI()
    {
        var go = new GameObject("TreeDialogueUI");
        go.transform.SetParent(transform, false);

        _canvas = go.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.WorldSpace;
        _canvas.sortingOrder = 50;

        var cg = go.AddComponent<CanvasGroup>();
        _group = cg;

        var rt = go.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(panelWidth * 200f, panelHeight * 200f);
        rt.localScale = Vector3.one * 0.005f;   // 像素→米: 1200px * 0.005 = 6m

        var bg = new GameObject("BG", typeof(Image));
        bg.transform.SetParent(go.transform, false);
        var bgRt = bg.GetComponent<RectTransform>();
        bgRt.anchorMin = Vector2.zero; bgRt.anchorMax = Vector2.one;
        bgRt.offsetMin = Vector2.zero; bgRt.offsetMax = Vector2.zero;
        var bgImg = bg.GetComponent<Image>();
        bgImg.color = new Color(0.04f, 0.05f, 0.08f, 0.74f);

        var txtGo = new GameObject("Text", typeof(Text), typeof(Outline));
        txtGo.transform.SetParent(go.transform, false);
        var txtRt = txtGo.GetComponent<RectTransform>();
        txtRt.anchorMin = Vector2.zero; txtRt.anchorMax = Vector2.one;
        txtRt.offsetMin = new Vector2(34f, 20f); txtRt.offsetMax = new Vector2(-34f, -20f);
        _text = txtGo.GetComponent<Text>();
        _text.font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei" }, fontSize);
        _text.fontSize = fontSize;
        _text.color = new Color(0.98f, 0.93f, 0.78f);
        _text.alignment = TextAnchor.MiddleCenter;
        _text.horizontalOverflow = HorizontalWrapMode.Wrap;
        _text.verticalOverflow = VerticalWrapMode.Overflow;
        _text.supportRichText = false;
        var outline = txtGo.GetComponent<Outline>();
        outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
        outline.effectDistance = new Vector2(2f, -2f);
        _text.text = "";
    }

    /// <summary>轮询测距触发（瞬移/物理时序均可靠）</summary>
    private void Update()
    {
        if (_playing != null) return;
        var player = GameObject.Find("Complete XR Origin Set Up Variant");
        if (player == null)
        {
            player = GameObject.Find("XR Origin (Complete)");
            if (player == null) return;
        }
        var cc = player.GetComponent<CharacterController>();
        Vector3 p = cc != null ? player.transform.TransformPoint(cc.center) : player.transform.position + Vector3.up;

        if (GameProgress.ArtifactsReturned == 3 && !GameProgress.TreeAwakened &&
            Vector3.Distance(transform.position, p) <= 5f)
        {
            _playing = StartCoroutine(AwakenTree());
            return;
        }

        if (TryShowMaskHint(p)) return;

        float r = triggerRadius;
        var sc = GetComponent<SphereCollider>();
        if (sc != null && sc.radius > r) r = sc.radius;
        Vector3 center = transform.position + Vector3.up * 1.3f;

        bool inside = Vector3.Distance(center, p) <= r;
        if (!inside) { _wasInside = false; return; }
        if (_wasInside) return;
        _wasInside = true;

        if (!GameProgress.TasksGiven)
            _playing = StartCoroutine(PlayIntro());
        else if (GameProgress.ArtifactsReturned >= 3)
            _playing = StartCoroutine(PlaySingle(idleDoneLine));
        else if (Time.time > _idleCooldown)
            _playing = StartCoroutine(PlaySingle(idleLine + "（已回收 " + GameProgress.ArtifactsReturned + "/3）"));
    }

    private bool TryShowMaskHint(Vector3 playerPosition)
    {
        if (maskGate == null || _maskHintShown || !GameProgress.TasksGiven || GameProgress.MaskReturned)
            return false;

        var towardGate = Vector3.ProjectOnPlane(maskGate.position - transform.position, Vector3.up).normalized;
        bool walkedTowardGate = Vector3.Dot(playerPosition - transform.position, towardGate) >= 1.4f;
        var camera = Camera.main;
        bool lookingTowardGate = camera != null && Vector3.Dot(
            Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized,
            Vector3.ProjectOnPlane(maskGate.position - camera.transform.position, Vector3.up).normalized) >= .7f;
        if (!walkedTowardGate && !lookingTowardGate)
            return false;

        _maskHintShown = true;
        _playing = StartCoroutine(PlaySingle("先沿左侧石道走，推开青铜门，前往纵目关卡。"));
        return true;
    }

    private IEnumerator PlayIntro()
    {
        if (_glow != null) _glow.intensity = _baseGlow * 1.7f;
        foreach (var line in introLines)
            yield return ShowLine(line);
        GameProgress.TasksGiven = true;
        if (_glow != null) _glow.intensity = _baseGlow * 1.25f;
        _playing = null;
    }

    private IEnumerator AwakenTree()
    {
        GameProgress.TreeAwakened = true;
        var glowObject = new GameObject("神树复苏金光");
        glowObject.transform.SetParent(transform, false);
        glowObject.transform.localPosition = Vector3.up * 2.4f;
        var awakening = glowObject.AddComponent<Light>();
        awakening.type = LightType.Point;
        awakening.color = new Color(1f,.70f,.27f);
        awakening.range = 12f;
        awakening.intensity = 0f;
        for (float elapsed = 0f; elapsed < 1.6f; elapsed += Time.deltaTime)
        {
            awakening.intensity = Mathf.SmoothStep(0f, 12f, elapsed / 1.6f);
            yield return null;
        }
        awakening.intensity = 12f;
        if (_glow) _glow.intensity = Mathf.Max(_glow.intensity, _baseGlow * 2.4f);

        yield return ShowLine("纵目面具、黄金权杖、金色神鸟，三件圣物皆已归位。");
        yield return ShowLine("三千年后，古蜀的光再次亮起。谢谢你，旅人。");
        yield return CampaignReturn.Show("神树苏醒\n三星堆之旅 · 通关", 7f);
        _playing = null;
    }

    private IEnumerator PlaySingle(string line)
    {
        _idleCooldown = Time.time + 12f;
        yield return ShowLine(line);
        _playing = null;
    }

    private IEnumerator ShowLine(string line)
    {
        _text.text = "【青铜神树】 " + line;
        float t = 0f;
        while (t < fadeIn) { t += Time.deltaTime; _group.alpha = t / fadeIn; yield return null; }
        _group.alpha = 1f;
        float dur = Mathf.Max(minDuration, line.Length * charSeconds);
        yield return new WaitForSeconds(dur);
        t = 0f;
        while (t < fadeIn) { t += Time.deltaTime; _group.alpha = 1f - t / fadeIn; yield return null; }
        _group.alpha = 0f;
        _text.text = "";
    }

    /// <summary>对话期间字幕悬浮在玩家前方（大场景版：跟随移动）</summary>
    private void LateUpdate()
    {
        if (_group == null || _group.alpha <= 0.01f) return;
        if (_cam == null)
        {
            var c = Camera.main;
            if (c == null) return;
            _cam = c.transform;
        }
        var canvasT = transform.Find("TreeDialogueUI");
        if (canvasT == null) return;

        // 位置：相机前方 followDistance 米、高度抬升
        Vector3 fwd = _cam.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.01f) fwd = _cam.transform.forward;
        fwd.Normalize();
        canvasT.position = _cam.position + fwd * followDistance + Vector3.up * followHeight;
        // 朝向：正对玩家
        Vector3 toCam = _cam.position - canvasT.position;
        toCam.y = 0f;
        if (toCam.sqrMagnitude > 0.01f)
            canvasT.rotation = Quaternion.LookRotation(-toCam.normalized, Vector3.up);
    }
}
