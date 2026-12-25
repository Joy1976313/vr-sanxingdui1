using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[RequireComponent(typeof(PushGate))]
public sealed class MaskGateEntrance : MonoBehaviour
{
    [SerializeField] private Material goldMaterial;
    [SerializeField, Tooltip("填写已加入构建列表的纵目关卡场景名")]
    private string destinationScene;

    private static readonly int Opening = Shader.PropertyToID("_Opening");
    private PushGate gate;
    private CanvasGroup plaque;
    private Renderer gold;
    private MaterialPropertyBlock glow;
    private Light spill;
    private bool canTravel;
    private bool loading;
    private bool assisted;

    private void Awake()
    {
        gate = GetComponent<PushGate>();
        gate.SetHeavyDoorTravel(86f);
        canTravel = !string.IsNullOrWhiteSpace(destinationScene) &&
            Application.CanStreamedLevelBeLoaded(destinationScene);
        BuildPlaque();
        BuildGold();
        if (!canTravel)
        {
            var stop = new GameObject("Portal boundary");
            stop.transform.SetParent(transform, false);
            stop.transform.localPosition = new Vector3(0f, 2f, 1.10f);
            stop.AddComponent<BoxCollider>().size = new Vector3(4.65f, 4.1f, .14f);
        }
    }

    private void LateUpdate()
    {
        if (gate.Locked || CampaignReturn.Offering) { plaque.alpha = 0f; return; }
        var eye = Camera.main;
        if (eye == null) return;
        Vector3 localEye = transform.InverseTransformPoint(eye.transform.position);

        // Only show the plaque to a player approaching from the temple side.
        bool near = Mathf.Abs(localEye.x) < 2.35f && localEye.z > -3.8f && localEye.z < .2f;
        CampaignReturn.CenterHint(plaque.GetComponent<Canvas>(), eye, near);
        plaque.alpha = Mathf.MoveTowards(plaque.alpha, near ? 1f : 0f, 4f * Time.deltaTime);
        if (!assisted && near && localEye.z > -1.65f && !gate.IsHeld && gate.OpenAngle < 53f)
        {
            assisted = true;
            gate.OpenAutomatically(86f);
        }

        float brightness = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3f, 59f, gate.OpenAngle));
        gold.enabled = brightness > .005f;
        glow ??= new MaterialPropertyBlock();
        glow.SetFloat(Opening, brightness);
        gold.SetPropertyBlock(glow);
        spill.intensity = 5f * brightness;

        if (canTravel && !loading && brightness > .60f &&
            Mathf.Abs(localEye.x) < 1.65f && localEye.z >= -1.65f && localEye.z < 2.2f)
        {
            loading = true;
            SceneManager.LoadSceneAsync(destinationScene);
        }
    }

    private void BuildPlaque()
    {
        var panel = new GameObject("纵目关卡", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasGroup), typeof(Image));
        panel.transform.SetParent(transform, false);
        panel.transform.localPosition = new Vector3(0f, 2.15f, -.8f);
        panel.transform.localScale = Vector3.one * .002f;
        var rect = (RectTransform)panel.transform;
        rect.sizeDelta = new Vector2(230f, 65f);
        panel.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        plaque = panel.GetComponent<CanvasGroup>();
        plaque.blocksRaycasts = false;
        plaque.alpha = 0f;
        var background = panel.GetComponent<Image>();
        background.color = new Color(.055f, .066f, .08f, .88f);
        background.raycastTarget = false;

        var caption = new GameObject("Title", typeof(RectTransform), typeof(Text));
        caption.transform.SetParent(panel.transform, false);
        var captionRect = (RectTransform)caption.transform;
        captionRect.anchorMin = Vector2.zero;
        captionRect.anchorMax = Vector2.one;
        captionRect.offsetMin = Vector2.zero;
        captionRect.offsetMax = Vector2.zero;
        var text = caption.GetComponent<Text>();
        text.font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "SimHei" }, 32);
        text.fontSize = 32;
        text.alignment = TextAnchor.MiddleCenter;
        text.text = "纵目关卡";
        text.color = new Color(1f, .93f, .78f);
        text.raycastTarget = false;
        CampaignReturn.SetupHint(text);
    }

    private void BuildGold()
    {
        var portal = GameObject.CreatePrimitive(PrimitiveType.Quad);
        portal.name = "Golden portal";
        portal.transform.SetParent(transform, false);
        portal.transform.localPosition = new Vector3(0f, 2.47f, .98f);
        portal.transform.localScale = new Vector3(4.85f, 5.1f, 1f);
        var collider = portal.GetComponent<Collider>();
        collider.enabled = false;
        Destroy(collider);
        gold = portal.GetComponent<Renderer>();
        gold.sharedMaterial = goldMaterial;
        gold.enabled = false;
        glow = new MaterialPropertyBlock();

        var light = new GameObject("Golden portal spill");
        light.transform.SetParent(transform, false);
        light.transform.localPosition = new Vector3(0f, 2f, -.4f);
        spill = light.AddComponent<Light>();
        spill.type = LightType.Point;
        spill.color = new Color(1f, .79f, .47f);
        spill.range = 6f;
        spill.intensity = 0f;
    }
}
