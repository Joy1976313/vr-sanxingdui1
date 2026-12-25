using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 太阳井滑轨镜的"选中-拉动"交互（金杖光束指向触发，桌面键鼠与手柄同构）：
/// - F 选中/取消：球形判定（镜心距光束 <0.65m 即命中，不依赖碰撞体，杜绝"按 F 没反应"）；
/// - 键盘：Q 按住向左拉、R 按住向右拉（displacement 减/增，滑轨全称 ±0.49m）；
/// - 手柄：对准镜子按按钮一选中，按住按钮一左右推摇杆调整滑轨；松开恢复行走。
/// - 选中反馈：镜子套金色脉冲光环（LineRenderer，跟随滑块移动）。
/// 由 WellOptics.Start 创建并注入 mirrors；光路接通判定仍在 WellOptics。
/// </summary>
public sealed class WellSlideInteraction : MonoBehaviour
{
    public const float SelectRadius = .65f;   // 镜心到光束的命中距离
    public const float SelectRange = 12f;     // 与金杖射程一致
    public const float AdjustSpeed = .35f;    // 米/秒：从尽头拉到中位约 1.3s
    const float RingRadius = .55f;

    public static WellSlideInteraction Instance { get; private set; }

    /// <summary>太阳井内按住按钮一时，手柄摇杆专用于调镜。</summary>
    public static bool SuppressWandMovement => Instance != null && Instance.isActiveAndEnabled && WandLink.FHeld;

    private bool wandHeld;
    private WellSlide[] slides;
    private WellSlide selected;
    internal WellSlide Selected => selected;
    internal string TowardCenter => selected.displacement * PlayerRelativeSign() > 0 ? "左" : "右";
    private LineRenderer ring;
    private MaterialPropertyBlock ringBlock;

    public void Setup(WellSlide[] slides)
    {
        this.slides = slides;
        Instance = this;
    }

    private void OnDisable()
    {
        if (Instance == this) Instance = null;
        SetSelected(null);
    }

    /// <summary>光路接通（WellOptics 完成判定）后调用：静默取消选中。</summary>
    public static void ClearSelection() => Instance?.SetSelected(null);

    /// <summary>金杖按 F：光束命中某镜则切换选中，未命中保持现状（防误取消）。</summary>
    public void HandleUse(Ray ray)
    {
        var hit = ClosestSlide(ray);
        if (hit == null) return;
        if (hit == selected)
        {
            SetSelected(null);
            return;
        }
        SetSelected(hit);
    }

    internal bool BeginWandAdjustment(Ray staffRay, Ray viewRay)
    {
        if (!WandLink.FHeld) return false;
        if (wandHeld && selected != null) return true;
        wandHeld = true;
        var hit = ClosestSlide(staffRay) ?? ClosestSlide(viewRay);
        SetSelected(hit);
        return hit != null;
    }

    private void Update()
    {
        if (!WandLink.FHeld && wandHeld)
        {
            wandHeld = false;
            SetSelected(null);
        }
        if (WandLink.FHeld && (!wandHeld || !selected) && Camera.main)
            CampaignTool.TryUsePuzzleTrigger(Camera.main);

        if (selected != null)
        {
            float delta = 0f;
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.qKey.isPressed) delta -= 1f;   // Q 向左
                if (kb.rKey.isPressed) delta += 1f;   // R 向右
            }
            if (WandLink.FHeld)
                delta += Mathf.Clamp(WandLink.MoveInput.x, -1f, 1f);   // 按钮一+摇杆
            if (delta != 0f)
                selected.Adjust(delta * PlayerRelativeSign() * AdjustSpeed * Time.deltaTime);
        }
        UpdateRing();
    }

    // "左右"以玩家为准：滑块位移沿滑轨局部 +right，把它投影到玩家水平右方向定正负
    private float PlayerRelativeSign()
    {
        var parent = selected.transform.parent;
        Vector3 axis = parent ? parent.TransformDirection(Vector3.right) : selected.transform.right;
        axis.y = 0f;
        var cam = Camera.main;
        Vector3 playerRight = cam ? cam.transform.right : Vector3.right;
        playerRight.y = 0f;
        if (axis.sqrMagnitude < 1e-4f || playerRight.sqrMagnitude < 1e-4f) return 1f;
        return Vector3.Dot(axis.normalized, playerRight.normalized) >= 0f ? 1f : -1f;
    }

    private WellSlide ClosestSlide(Ray ray)
    {
        if (slides == null) return null;
        WellSlide best = null;
        float bestOffset = SelectRadius;
        foreach (var slide in slides)
        {
            if (slide == null || slide.Mirror == null) continue;
            Vector3 toMirror = slide.Mirror.position - ray.origin;
            float along = Vector3.Dot(toMirror, ray.direction);
            if (along < .05f || along > SelectRange) continue;
            // Include the statue below the mirror, with a small angular allowance at distance.
            float offset = Vector3.Cross(ray.direction, toMirror).magnitude;
            for (int i = 1; i <= 3; i++)
                offset = Mathf.Min(offset, Vector3.Cross(ray.direction, toMirror - Vector3.up * (.25f*i)).magnitude);
            offset /= 1f + .045f * along;
            if (offset < bestOffset)
            {
                bestOffset = offset;
                best = slide;
            }
        }
        return best;
    }

    private void SetSelected(WellSlide slide)
    {
        selected = slide;
        if (slide == null)
        {
            if (ring != null) ring.enabled = false;
            return;
        }
        EnsureRing();
        ring.enabled = true;
    }

    private void EnsureRing()
    {
        if (ring != null) return;
        ring = new GameObject("Selected mirror ring").AddComponent<LineRenderer>();
        ring.loop = true;
        ring.positionCount = 49;
        ring.startWidth = .035f;
        ring.endWidth = .035f;
        ring.sharedMaterial = RuntimeMaterialAssets.MirrorSelectRing;   // 导入资产（运行时现建 URP 材质会粉紫）
    }

    private void UpdateRing()
    {
        if (selected == null || selected.Mirror == null || ring == null || !ring.enabled) return;
        Vector3 center = selected.Mirror.position;
        float pulse = .8f + .3f * Mathf.Sin(Time.time * 4f);
        if (ringBlock == null) ringBlock = new MaterialPropertyBlock();
        ringBlock.SetColor("_BaseColor", new Color(1.6f, 1f, .3f) * pulse);
        ring.SetPropertyBlock(ringBlock);
        for (int i = 0; i < ring.positionCount; i++)
        {
            float angle = i / (float)(ring.positionCount - 1) * Mathf.PI * 2f;
            ring.SetPosition(i, center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * RingRadius);
        }
    }
}
