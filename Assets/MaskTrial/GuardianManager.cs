using System.Collections;
using UnityEngine;

/// <summary>
/// 小关③总控：机会次数(3次)、被撞失败流程(黑屏→传回L02→L03走廊)、通关检测(穿过石像阵)。
/// 挂场景任意物体(GuardianManager)。
/// </summary>
[AddComponentMenu("三星堆/石像关总控")]
public sealed class GuardianManager : MonoBehaviour
{
    public static GuardianManager Instance { get; private set; }

    [Header("引用")]
    [SerializeField] private GuardianCtrl[] guardians;
    [SerializeField] private Transform player;

    [Header("失败/重生")]
    [Tooltip("被撞后传回此点(L02→L03连接走廊)")]
    [SerializeField] private Vector3 respawnPoint = new Vector3(50.6f, 0.1f, 0f);
    [SerializeField] private int maxChances = 3;

    [Header("通关")]
    [Tooltip("通关判定盒中心(第三关东侧出口凹室)")]
    [SerializeField] private Vector3 finishCenter = new Vector3(83.4f, 0.5f, 1.2f);
    [Tooltip("判定盒半尺寸")]
    [SerializeField] private Vector3 finishHalfSize = new Vector3(1.2f, 2f, 1.5f);

    public bool Finished => finished;

    public int Chances { get; private set; }
    private bool finished;
    private Coroutine fadeCo;
    private MaskRouteManager route;
    private GoldenMaskWearable mask;
    private bool finishHintShown; private BronzeGaze gallery;

    private void Awake()
    {
        Instance = this; gallery = gameObject.AddComponent<BronzeGaze>();
        Chances = maxChances;
    }

    private void Start()
    {
        foreach (var g in guardians) g.Init(player);
        route = FindFirstObjectByType<MaskRouteManager>();
        mask = FindFirstObjectByType<GoldenMaskWearable>();
    }

    private void Update()
    {
        if (finished) return;
        // 玩家进入出口凹室判定盒 = 通过
        var d = player.position - finishCenter;
        if (Mathf.Abs(d.x) < finishHalfSize.x &&
            Mathf.Abs(d.y) < finishHalfSize.y &&
            Mathf.Abs(d.z) < finishHalfSize.z)
        {
            if (!mask || !mask.IsEquipped || !route || !route.Completed || !gallery.Solved)
            {
                if (!finishHintShown)
                    StartCoroutine(CampaignReturn.Show("先戴上纵目面具，完成石路和三像共鸣，再穿过石像阵。", 3.5f));
                finishHintShown = true;
                return;
            }
            finished = true;
            foreach (var g in guardians) g.ResetGuardian(seal: true);   // 全体归位+永久封印
            Debug.Log("[石像关] 通过!石像全部归位沉睡。机会剩余 " + Chances);
            CampaignReturn.Begin(CampaignReturn.Artifact.Mask);
        }
        else finishHintShown = false;
    }

    /// <summary>调试跳关面板用：机会重置 + 石像复位 + 玩家传回走廊。</summary>
    public void DebugReset()
    {
        Chances = maxChances;
        TeleportPlayer();
        foreach (var g in guardians) g.ResetGuardian();
        if (fadeCo != null) StopCoroutine(fadeCo);
        if (fade != null) fade.alpha = 0f;
        Debug.Log("[石像关] 调试重置：机会与石像已复位，玩家已传回走廊");
    }

    /// <summary>调试跳关面板用：把面具/石路/三印共鸣全部置为完成，走进东侧出口凹室即可触发传送。</summary>
    public void DebugForceReady()
    {
        mask = mask != null ? mask : FindFirstObjectByType<GoldenMaskWearable>();
        if (mask != null && !mask.IsEquipped) mask.DesktopEquip();
        route = route != null ? route : FindFirstObjectByType<MaskRouteManager>();
        if (route != null) route.DebugForceComplete();
        if (gallery != null) gallery.DebugSolve();
        Debug.Log("[石像关] 调试：面具/石路/三印已置为完成——走进东侧出口凹室触发传送");
    }

    /// <summary>GuardianCtrl 撞到玩家时调用。</summary>
    public void OnGuardianHit()
    {
        if (finished) return;
        Chances--;
        Debug.Log("[石像关] 被撞击! 剩余机会 " + Chances + "/" + maxChances);
        if (fadeCo != null) StopCoroutine(fadeCo);
        if (Chances <= 0)
        {
            Debug.Log("[石像关] 机会用尽——黑屏重开(石像复位, 机会重置)");
            fadeCo = StartCoroutine(FailAndRestart());
        }
        else
        {
            fadeCo = StartCoroutine(HitAndRespawn());
        }
    }

    private IEnumerator HitAndRespawn()
    {
        yield return FadeScreen(0.2f, 0.8f, 0.15f);
        TeleportPlayer();
        foreach (var g in guardians) g.ResetGuardian();
        yield return new WaitForSeconds(0.3f);
        yield return FadeScreen(0.25f, 0f, 0.4f);
        Debug.Log("[石像关] 已传回走廊, 石像复位。重新冲阵!");
    }

    private IEnumerator FailAndRestart()
    {
        yield return FadeScreen(0.3f, 0.85f, 0.3f);
        TeleportPlayer();
        Chances = maxChances;
        foreach (var g in guardians) g.ResetGuardian();
        yield return new WaitForSeconds(0.5f);
        yield return FadeScreen(0.3f, 0f, 0.5f);
        Debug.Log("[石像关] 重新开始——3次机会已重置");
    }

    private void TeleportPlayer()
    {
        var cc = player.GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;
        player.transform.position = respawnPoint;
        if (cc != null) cc.enabled = true;
    }

    // ---------- 黑屏渐变 ----------
    private CanvasGroup fade;
    private IEnumerator FadeScreen(float fadeInSec, float holdAlpha, float fadeOutSec)
    {
        if (fade == null) BuildFade();
        float t = 0;
        while (t < fadeInSec) { t += Time.deltaTime; fade.alpha = t / fadeInSec * holdAlpha; yield return null; }
        fade.alpha = holdAlpha;
        t = 0;
        while (t < fadeOutSec) { t += Time.deltaTime; fade.alpha = holdAlpha * (1 - t / fadeOutSec); yield return null; }
        fade.alpha = 0;
    }

    private void BuildFade()
    {
        var cam = Camera.main; if (cam == null) return;
        var go = new GameObject("GuardianFadeUI");
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        fade = go.AddComponent<CanvasGroup>();
        fade.alpha = 0;
        var img = new GameObject("IMG", typeof(UnityEngine.UI.Image)).GetComponent<UnityEngine.UI.Image>();
        img.transform.SetParent(go.transform, false);
        img.color = new Color(0, 0, 0, 1);
        var rt = img.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        var scaler = go.AddComponent<UnityEngine.UI.CanvasScaler>();
        scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
    }
}

