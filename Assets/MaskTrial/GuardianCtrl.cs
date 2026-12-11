using UnityEngine;

/// <summary>
/// 小关③·石像守卫：沉睡 → 玩家进入警戒半径 → 冲锋 → 被玩家注视 → 定身(金色发光)。
/// 视线离开后余韵2秒内没再看回来才解冻；贴身 → 撞击扣机会。
/// 注视判定 = 双轴分离：水平夹角<30° 且 垂直夹角<40°（仰头看高石像也有效，近距离自动放宽）。
/// 挂在每尊 Guardian 上（L03_Guardian_01~06）。
/// </summary>
[AddComponentMenu("三星堆/石像守卫")]
public sealed class GuardianCtrl : MonoBehaviour
{
    [Header("行为参数")]
    [SerializeField] private float aggroRadius = 8f;      // 玩家靠近到此距离苏醒
    [SerializeField] private float chargeSpeed = 1.0f;    // 冲锋速度(慢于玩家4.5,给反应时间)
    [SerializeField] private float stopDistance = 0.9f;   // 距玩家多近算"撞击"

    [Header("注视判定(双轴分离)")]
    [Tooltip("水平夹角小于此值 = 注视中(左右)")]
    [SerializeField] private float gazeAngleH = 30f;
    [Tooltip("垂直夹角小于此值 = 注视中(上下, 仰头看高石像也有效)")]
    [SerializeField] private float gazeAngleV = 40f;
    [Tooltip("近距离时角度自动放宽的倍率上限")]
    [SerializeField] private float closeBoost = 1.5f;
    [Tooltip("开始放宽的距离(米)")]
    [SerializeField] private float closeDistance = 8f;
    [Tooltip("注视多久才定身(防扫一眼就冻)")]
    [SerializeField] private float gazeHold = 0.25f;

    [Header("定身余韵")]
    [Tooltip("视线离开后维持定身的秒数——期间看回来则继续定身")]
    [SerializeField] private float frozenMemory = 2f;

    [Header("定身视觉(金色边缘光)")]
    [SerializeField] private Color glowColor = new Color(1f, 0.78f, 0.25f);   // 金色
    [Tooltip("边缘光宽度(越小光带越宽)")]
    [SerializeField] private float rimPower = 3f;

    private enum State { Sleeping, Charging, Frozen, Sealed }
    private State state = State.Sleeping;
    private Transform player;
    private Camera cam;
    private float gazeTimer;
    private float memoryTimer;             // 余韵倒计时
    private Vector3 sleepPos;
    private Renderer[] renderers;
    private bool glowing;
    private static Shader fresnelShader;

    public bool IsThreatening => state == State.Charging;

    private void Awake()
    {
        sleepPos = transform.position;
        renderers = GetComponentsInChildren<Renderer>();
        if (fresnelShader == null)
            fresnelShader = Shader.Find("Shader Graphs/Unlit_Fresnel");   // XRI Starter Assets 自带
    }

    public void Init(Transform playerRoot)
    {
        player = playerRoot;
        cam = playerRoot.GetComponentInChildren<Camera>();
    }

    private void Update()
    {
        if (player == null || cam == null) return;
        float dist = HorizontalDist();

        switch (state)
        {
            case State.Sleeping:
                if (dist < aggroRadius) state = State.Charging;
                break;

            case State.Sealed:
                // 已通关封印——永远沉睡, 不再苏醒
                break;

            case State.Charging:
                if (IsGazed())
                {
                    gazeTimer += Time.deltaTime;
                    if (gazeTimer >= gazeHold)
                    {
                        state = State.Frozen;
                        gazeTimer = 0f;
                        memoryTimer = frozenMemory;
                        SetGlow(true);
                    }
                }
                else gazeTimer = 0f;

                if (dist > stopDistance)
                {
                    Vector3 dir = player.position - transform.position;
                    dir.y = 0f;
                    transform.position += dir.normalized * chargeSpeed * Time.deltaTime;
                    transform.rotation = Quaternion.LookRotation(dir);
                }
                else
                {
                    // 撞击!
                    state = State.Sleeping;
                    transform.position = sleepPos;
                    SetGlow(false);
                    GuardianManager.Instance.OnGuardianHit();
                }
                break;

            case State.Frozen:
                if (IsGazed())
                {
                    // 看回来了——继续定身, 计时器刷新
                    memoryTimer = frozenMemory;
                }
                else
                {
                    memoryTimer -= Time.deltaTime;
                    if (memoryTimer <= 0f)
                    {
                        state = State.Charging;
                        SetGlow(false);
                    }
                }
                break;
        }
    }

    /// <summary>双轴分离注视判定：水平夹角 < gazeAngleH×boost 且 垂直夹角 < gazeAngleV×boost。
    /// 近距离(closeDistance内)boost线性升到closeBoost——越近容差越大。</summary>
    private bool IsGazed()
    {
        // 视线方向：眼动仪在线（GazeTracker 有新鲜数据）时用真实视线，否则回退相机（头部）朝向
        Vector3 fwd = cam.transform.forward;
        var gaze = GazeTracker.Instance;
        if (gaze != null && gaze.HasDirection) fwd = gaze.WorldDirection;

        // 石像胸口参考点(玩家视线合理落点)
        Vector3 toMe = transform.position + Vector3.up * 1.5f - cam.transform.position;

        // 水平夹角：投影到地面平面
        Vector3 fwdH = new Vector3(fwd.x, 0f, fwd.z);
        Vector3 toH = new Vector3(toMe.x, 0f, toMe.z);
        float angH = Vector3.Angle(fwdH, toH);

        // 垂直判定：视线pitch与目标仰角之差
        float flatDist = toH.magnitude;                 // 水平距离
        float dy = toMe.y;                              // 目标相对玩家的高度差
        float targetPitch = Mathf.Atan2(dy, Mathf.Max(flatDist, 0.01f)) * Mathf.Rad2Deg;   // 目标相对玩家的仰角
        float lookPitch = Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg;        // 视线自身俯仰角
        float angVPitch = Mathf.Abs(lookPitch - targetPitch);

        // 距离自适应放宽
        float boost = 1f;
        var dist = flatDist;
        if (dist < closeDistance)
            boost = Mathf.Lerp(closeBoost, 1f, dist / closeDistance);

        return angH < gazeAngleH * boost && angVPitch < gazeAngleV * boost;
    }

    private void SetGlow(bool on)
    {
        if (glowing == on) return;
        glowing = on;
        foreach (var r in renderers)
        {
            var mats = r.sharedMaterials;          // 读原材质数组(不实例化)
            if (on)
            {
                // 叠加菲涅尔边缘光材质到末尾槽(XRI高亮同款用法: 只亮轮廓, 不亮整体)
                var fres = new Material(fresnelShader);
                fres.SetColor("_BaseColor", Color.clear);     // 主体透明
                fres.SetColor("_RimColor", glowColor);       // 边缘金色
                fres.SetFloat("_RimPower", rimPower);
                var withRim = new Material[mats.Length + 1];
                for (int i = 0; i < mats.Length; i++) withRim[i] = mats[i];
                withRim[mats.Length] = fres;
                r.sharedMaterials = withRim;
            }
            else
            {
                // 移除叠加材质(找 _RimColor 属性存在的槽)
                var trimmed = new System.Collections.Generic.List<Material>();
                foreach (var m in r.sharedMaterials)
                    if (!m.HasProperty("_RimColor")) trimmed.Add(m);
                r.sharedMaterials = trimmed.ToArray();
            }
        }
    }

    private float HorizontalDist()
    {
        Vector3 d = player.position - transform.position;
        d.y = 0f;
        return d.magnitude;
    }

    /// <summary>失败重开/成功后调用：全体回沉睡位。seal=true 时永久封印(通关后)。</summary>
    public void ResetGuardian(bool seal = false)
    {
        transform.position = sleepPos;
        state = seal ? State.Sealed : State.Sleeping;
        gazeTimer = 0f;
        memoryTimer = 0f;
        SetGlow(false);
    }
}
