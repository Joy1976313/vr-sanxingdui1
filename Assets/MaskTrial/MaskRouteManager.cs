using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 视路子关总控：
/// - 启动时扫描 77 块石板 → 每块上方生成隐形 Trigger
/// - 生成随机路线（起点边→对岸相邻链），isCorrect 动态写入
/// - 踩对：进度+1，已踩板永久安全
/// - 踩错：暗角闪 + 玩家/面具传回祭台 + 生成新路线 + 显形区解锁
/// - 走完：完成提示
/// 挂在场景任意空物体上（建议命名 RouteManager）。
/// </summary>
[AddComponentMenu("三星堆/视路总控")]
public sealed class MaskRouteManager : MonoBehaviour
{
    [Header("引用")]
    [SerializeField] private GoldenMaskWearable mask;        // 面具
    [SerializeField] private RouteRevealZone revealZone;    // 显形触发区
    [SerializeField] private Transform slabRoot;            // "03 Limestone floor" 组
    [SerializeField] private Transform routeBarsRoot;       // "04 MASK ON" 发光条组
    [SerializeField] private Transform exitPoint;           // 对岸终点(完成检测区中心)

    [Header("路线参数")]
    [SerializeField] private int routeLengthMin = 7;
    [SerializeField] private int routeLengthMax = 9;
    [SerializeField] private float neighborDistance = 2.2f; // 相邻板判定距离(网格2m+容差)

    [Header("失败参数")]
    [SerializeField] private Vector3 maskRestPosition = new Vector3(-25.5f, -0.44f, -1.28f);
    [SerializeField] private float failDelay = 0.35f;

    [Header("完成")]
    [SerializeField] private string completeMessage = "石阶尽处，神殿之门已开……";

    private readonly List<Transform> slabs = new List<Transform>();
    private readonly List<SlabTrigger> triggers = new List<SlabTrigger>();
    private readonly List<Transform> routeBars = new List<Transform>();  // 发光条资源池
    private readonly HashSet<Transform> currentRoute = new HashSet<Transform>();
    private readonly HashSet<Transform> walked = new HashSet<Transform>();  // 已踩过的正确板(永久安全)
    private readonly List<Transform> xSorted = new List<Transform>();

    private bool attemptActive;   // 本次尝试进行中
    private bool completed;
    public bool Completed => completed;

    /// <summary>调试跳关：直接标记石路完成（配合"设置已通关"测试传送链）。</summary>
    public void DebugForceComplete() => completed = true;

    private void Start()
    {
        ScanSlabs();
        // 【固定路线模式】美术原版 04 MASK ON 组摆的就是唯一正确路线——
        // 不再随机生成、不再挪动发光条。恢复美术原始摆放。
        attemptActive = true;   // 尝试开启（失败流程中会暂时关闭）
        // 路线判定：从发光条位置反推正确石板——每根条的XZ(取整到最近网格)对应一块板
        DetectRouteFromBars();
        Debug.Log("[视路] 固定路线模式：美术原版路线，共 " + currentRoute.Count + " 块");
    }

    private void ScanSlabs()
    {
        slabs.Clear(); triggers.Clear();
        foreach (Transform s in slabRoot)
        {
            var go = new GameObject("SlabTrig_" + s.name);
            go.transform.SetParent(transform, false);
            var bc = go.AddComponent<BoxCollider>();
            bc.isTrigger = true;
            // 石板约1.94m见方; 触发器略小, 避免缝隙误触
            bc.size = new Vector3(1.8f, 1.2f, 1.8f);
            go.transform.position = s.position + Vector3.up * 0.45f;
            var trig = go.AddComponent<SlabTrigger>();
            trig.Init(this);
            trig.slabIndex = triggers.Count;
            triggers.Add(trig);
            slabs.Add(s);
        }
        Debug.Log("[视路] 已生成 " + triggers.Count + " 个石板触发器");
    }

    private void ScanRouteBars()
    {
        routeBars.Clear();
        // 04组的直接子物体本身就是发光条(无子物体)——直接收集;
        // 兼容多层结构: 把每个子树的所有节点(含自身)都收进池
        foreach (Transform bar in routeBarsRoot)
        {
            routeBars.Add(bar);
            routeBars.AddRange(GetDescendants(bar));
        }
    }

    private static IEnumerable<Transform> GetDescendants(Transform t)
    {
        foreach (Transform c in t)
        {
            yield return c;
            foreach (var d in GetDescendants(c)) yield return d;
        }
    }

    /// <summary>固定路线模式：恢复美术原版 04 MASK ON 的原始摆放。
    /// 正确石板 = 发光条贴着的板（条的XZ四舍五入到最近板网格）。
    /// 先调 RestoreBarsToArtOriginal() 把条子摆回美术原位，再反推判定。</summary>
    private void DetectRouteFromBars()
    {
        currentRoute.Clear(); walked.Clear();
        // 美术原版的条子位置（勘查记录）: 98条覆盖 x:-12~12, z:0~4, y:0.01~0.03
        // 但编辑态条子当前在地底(y=-50)——只有 Play 首次启动时是原位。
        // 稳妥做法: 从场景序列化数据无法拿"原位"→ 直接按美术原版路线反推:
        // 原版光路覆盖的板 = 条子网格。这里用条子【当前激活位置】(Play启动时=原位)判定:
        foreach (Transform bar in routeBarsRoot)
        {
            if (bar.position.y < -1f) continue;   // 跳过被藏起来的
            // 条子XZ → 最近板
            foreach (var s in slabs)
            {
                if (Mathf.Abs(s.position.x - bar.position.x) < 1.1f &&
                    Mathf.Abs(s.position.z - bar.position.z) < 1.1f)
                {
                    currentRoute.Add(s);
                    break;
                }
            }
        }
        // 兜底: 若条子全在地底(比如中途重载), 用 z=0 行直线
        if (currentRoute.Count == 0)
        {
            foreach (var s in slabs)
                if (Mathf.Approximately(s.position.z, 0f)) currentRoute.Add(s);
            Debug.LogWarning("[视路] 条子原位丢失, 兜底z=0直线");
        }
        // 写入判定
        for (int i = 0; i < triggers.Count; i++)
            triggers[i].isCorrect = currentRoute.Contains(slabs[i]);
    }

    // ---------- 判定回调 ----------

    public void OnCorrectSlab(SlabTrigger trig)
    {
        if (!attemptActive || completed) return;
        walked.Add(slabs[trig.slabIndex]);
        Debug.Log("[视路] 踩对 ✓ 进度 " + walked.Count + "/" + currentRoute.Count);
        if (walked.Count >= currentRoute.Count)
            StartCoroutine(CompleteRoutine());
    }

    public void OnWrongSlab(SlabTrigger trig)
    {
        if (!attemptActive || completed) return;
        attemptActive = false;
        Debug.Log("[视路] 踩错 ✗ @" + trig.name);
        StartCoroutine(FailRoutine());
    }

    private IEnumerator FailRoutine()
    {
        // ① 暗角闪烁（黑屏渐入渐出代替）
        yield return FadeTo(.45f, .1f);
        // ② 玩家传回祭台（面具保持佩戴——不摘, 省去重新抓戴的繁琐）
        ResetPlayerToMask();
        yield return new WaitForSecondsRealtime(Mathf.Clamp(failDelay, 0f, .06f));
        yield return FadeTo(0f, .14f);
        // ③ 面具不回收: 玩家仍佩戴, 直接重新走近石板区即可再次显形
        // ④ 固定路线不变, 解锁显形区
        revealZone.ResetForRetry();
        attemptActive = true;
        Debug.Log("[视路] 已重置——传回祭台(面具仍佩戴), 重新靠近石板区看路线");
    }

    private void ResetPlayerToMask()
    {
        var player = GameObject.Find("Complete XR Origin Set Up Variant");
        if (player == null) player = GameObject.Find("XR Origin (Complete)");
        if (player == null) return;
        var cc = player.GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;
        player.transform.position = maskRestPosition + new Vector3(1.5f, 0.5f, 0f); // 祭台旁
        if (cc != null) cc.enabled = true;
    }

    // ---------- 完成 ----------
    private IEnumerator CompleteRoutine()
    {
        completed = true;
        attemptActive = false;
        yield return FadeTo(.12f, .08f);
        yield return FadeTo(0f, .12f);
        // 点亮整条路线作为奖励演出
        routeBarsRoot.gameObject.SetActive(true);
        Debug.Log("[视路] " + completeMessage);
    }

    // ---------- 暗角/黑屏渐变工具 ----------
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
        var go = new GameObject("RouteFadeUI");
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
        // Screen-space overlays must remain at the scene root.
        var scaler = go.AddComponent<UnityEngine.UI.CanvasScaler>();
        scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
    }
}
