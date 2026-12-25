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
    [SerializeField] Vector3 exitMin = new Vector3(82.58f,-.35f,-.2f);
    [SerializeField] Vector3 exitMax = new Vector3(84.4f,2.5f,2.5f);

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

    bool respawning, warned;
    Camera view;

    internal bool InsideExit(Vector3 p)
    {
        // Teleport_Trigger_Reference at x=82.58. Inner wall faces z=-.20 and 2.50.
        return p.x>=exitMin.x && p.x<exitMax.x && p.z>exitMin.z && p.z<exitMax.z &&
               p.y>=exitMin.y && p.y<exitMax.y;
    }

    void LateUpdate()
    {
        if(finished || respawning || !player)return;
        bool ready=mask && mask.IsEquipped && route && route.Completed && gallery && gallery.Solved;
        if(InsideExit(player.position))
        {
            if(!ready)
            {
                if(!finishHintShown)
                    StartCoroutine(CampaignReturn.Show("请先戴上面具、走完石路并完成三像共鸣。",3f));
                finishHintShown=true;
                return;
            }
            finished=true;
            foreach(var g in guardians)g.ResetGuardian(seal:true);
            CampaignReturn.Begin(CampaignReturn.Artifact.Mask);
            return;
        }
        finishHintShown=false;
        if(player.position.x<54f && !warned)return;
        if(!view)view=Camera.main;
        GuardianCtrl target=null;
        if(view && mask && mask.IsEquipped)
        {
            var tracker=GazeTracker.Instance;
            Ray gaze=tracker!=null && tracker.HasDirection ? tracker.GazeRay :
                new Ray(view.transform.position,view.transform.forward);
            float best=12f;
            foreach(var g in guardians)
            {
                float angle=g.FocusAngle(gaze);
                if(angle<best){best=angle;target=g;}
            }
        }
        foreach(var g in guardians)
        {
            if(g.Advance(Time.deltaTime,g==target))
            {
                OnGuardianHit();
                return;
            }
            if(!warned && g.AwakeInHall)
            {
                warned=true;
                StartCoroutine(CampaignReturn.Show("巨人已苏醒 · 盯住一尊，它就停下\n移开视线它会追来 · 冲入传送格",2.5f));
            }
        }
    }

    /// <summary>调试跳关面板用：机会重置 + 石像复位 + 玩家传回走廊。</summary>
    public void DebugReset()
    {
        respawning=false;
        warned=false;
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
        if (finished || respawning) return;
        respawning=true;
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
        yield return FadeTo(.45f, .1f);
        TeleportPlayer();
        foreach (var g in guardians) g.ResetGuardian();
        yield return null;
        yield return FadeTo(0f, .14f);
        respawning=false;
        Debug.Log("[石像关] 已传回走廊, 石像复位。重新冲阵!");
    }

    private IEnumerator FailAndRestart()
    {
        yield return FadeTo(.45f, .1f);
        TeleportPlayer();
        Chances = maxChances;
        foreach (var g in guardians) g.ResetGuardian();
        yield return null;
        yield return FadeTo(0f, .14f);
        respawning=false;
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
    private IEnumerator FadeTo(float target, float seconds)
    {
        if (!fade) BuildFade();
        if (!fade) yield break;
        float start = fade.alpha;
        for (float t = 0; t < seconds; t += Time.unscaledDeltaTime)
        {
            fade.alpha = Mathf.SmoothStep(start, target, t / seconds);
            yield return null;
        }
        fade.alpha = target;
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
        img.raycastTarget = false;
        img.color = new Color(0, 0, 0, 1);
        var rt = img.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        var scaler = go.AddComponent<UnityEngine.UI.CanvasScaler>();
        scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
    }
}
