using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// RingCave 出生点引导提示：进入场景后自动在玩家前方显示一次指引文字。
/// "继续向前，靠近神树能获得提示。"
/// 挂在任意场景物体上即可（建议挂 TreeNPC 或出生点标记物）。
/// </summary>
[AddComponentMenu("三星堆/出生引导")]
[DefaultExecutionOrder(500)]
public class SpawnHint : MonoBehaviour
{
    [SerializeField] private string hint = "继续向前，登上阶梯——靠近神树，能获得指引。";
    [SerializeField] private float showDelay = 1.2f;    // 进场景后延迟(给加载留呼吸)
    [SerializeField] private float holdSeconds = 5f;    // 文字停留时长

    private Text _text;
    private CanvasGroup _group;
    private Transform _cam;
    private Transform panel;
    private void OnDestroy() { if (panel) Destroy(panel.gameObject); }
    private void OnDisable() { if (panel) panel.gameObject.SetActive(false); }
    private void OnEnable() { if (panel) panel.gameObject.SetActive(true); }
    private bool _shown;

    private IEnumerator Start()
    {
        BuildUI();
        yield return new WaitForSeconds(showDelay);
        if (_shown) yield break;
        _shown = true;
        yield return ShowHint();
    }

    private void BuildUI()
    {
        var go = new GameObject("SpawnHintUI");
        // Keep the caption independent of the scaled tree mesh.
        panel = go.transform;

        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 40;

        _group = go.AddComponent<CanvasGroup>();
        _group.alpha = 0f;

        var rt = go.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(660f, 96f);
        rt.localScale = Vector3.one * .0018f;

        var bg = new GameObject("BG", typeof(Image));
        bg.transform.SetParent(go.transform, false);
        var bgRt = bg.GetComponent<RectTransform>();
        bgRt.anchorMin = Vector2.zero; bgRt.anchorMax = Vector2.one;
        bgRt.offsetMin = Vector2.zero; bgRt.offsetMax = Vector2.zero;
        bg.GetComponent<Image>().color = new Color(0.04f, 0.05f, 0.08f, 0.66f);

        var txtGo = new GameObject("Text", typeof(Text), typeof(Outline));
        txtGo.transform.SetParent(go.transform, false);
        var txtRt = txtGo.GetComponent<RectTransform>();
        txtRt.anchorMin = Vector2.zero; txtRt.anchorMax = Vector2.one;
        txtRt.offsetMin = new Vector2(12f, 5f); txtRt.offsetMax = new Vector2(-12f, -5f);
        _text = txtGo.GetComponent<Text>();
        _text.font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei" }, 29);
        _text.fontSize = 29;
        _text.color = new Color(0.95f, 0.88f, 0.7f);
        _text.alignment = TextAnchor.MiddleCenter;
        _text.horizontalOverflow = HorizontalWrapMode.Wrap;
        _text.verticalOverflow = VerticalWrapMode.Overflow;
        _text.supportRichText = false;
        var outline = txtGo.GetComponent<Outline>();
        outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
        outline.effectDistance = new Vector2(2f, -2f);
        CampaignReturn.Caption(canvas, bg.GetComponent<Image>(), _text);
        _text.text = hint;
    }

    private IEnumerator ShowHint()
    {
        // 淡入
        float t = 0f;
        while (t < 0.4f) { t += Time.deltaTime; _group.alpha = t / 0.4f; yield return null; }
        _group.alpha = 1f;
        yield return new WaitForSeconds(holdSeconds);
        // 淡出
        t = 0f;
        while (t < 0.6f) { t += Time.deltaTime; _group.alpha = 1f - t / 0.6f; yield return null; }
        _group.alpha = 0f;
    }

    /// <summary>提示期间悬浮在玩家前方</summary>
    private void LateUpdate()
    {
        if (_group == null || _group.alpha <= 0.01f) return;
        if (_cam == null)
        {
            var c = Camera.main;
            if (c == null) return;
            _cam = c.transform;
        }
        var canvasT = panel;
        if (canvasT == null) return;
        // A later objective replaces the one-time arrival hint.
        if (CampaignReturn.HasActiveHint || _cam.Find("关卡提示") || _cam.Find("TreeDialogueUI"))
        {
            canvasT.gameObject.SetActive(false);
            return;
        }
        canvasT.SetPositionAndRotation(_cam.position + _cam.forward * 1.75f - _cam.up * .135f, _cam.rotation);
    }
}
