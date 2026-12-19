using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

/// <summary>
/// 双目视差（左右分屏 SBS）：自制 3D 眼镜屏用。主相机保持为"头部"（全屏渲染天空盒背景），
/// 左右眼相机挂在头部相机下（±IPD/2），各渲染半屏场景、只清深度盖在背景上——
/// 与 IMU 头追 / XR 模拟器 / 眼动追踪互不冲突，转场自动重建。
/// F2 开关；[ ] 键实时调瞳距（影响立体纵深）；;（分号）把双目画面整体旋转 180°
/// （眼镜光学倒像/装反补偿：若开启双目后按 W 后退、按 A 向右，按 ; 一次即可）。
/// 真 VR 头显接入时自动让位。
/// 若场景里另外放置了 CaveStereoRig（离轴立体，接管同一开关），本组件自动不挂载/不生效。
/// </summary>
[DefaultExecutionOrder(300)]
public sealed class StereoSBS : MonoBehaviour
{
    [SerializeField, Range(0.05f, 0.08f), Tooltip("瞳距(米)：两眼相机间距，影响立体纵深强度")]
    private float ipd = 0.064f;
    // F2 开关状态与倒像补偿跨场景保留：组件按相机重建（转场自动重挂），状态必须静态
    private static bool StereoOn = true;
    private static bool Flip180;

    private Camera head;          // 主相机 = 头部（全屏背景）
    private Camera leftEye, rightEye;
    private int originalMask;
    private float appliedIpd = -1f;
    private bool setup;
    private bool caveRigTakesOver;   // 场景里放置了 CaveStereoRig 时，立体与 F2 开关都由它接管

    void OnEnable()
    {
        caveRigTakesOver = FindFirstObjectByType<CaveStereoRig>() != null;
        BootstrapCheck();
        SceneManager.sceneLoaded += OnSceneLoaded;
        Application.onBeforeRender += OnBeforeRender;
    }

    void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        Application.onBeforeRender -= OnBeforeRender;
        Teardown();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoAttach()
    {
        Attach();
        SceneManager.sceneLoaded += (_, _) => Attach();
        SceneManager.activeSceneChanged += (_, _) => Attach();
        Debug.Log("[双目] SBS 组件就绪：F2 开关，[ ] 调瞳距，; 画面旋转180°（仅桌面模式生效）");
    }

    // 挂到"当前活动场景"的相机；场景切换回调触发时旧场景实例还活着，
    // 必须主动转移到新相机，否则换场景后双目失效
    static void Attach()
    {
        if (FindFirstObjectByType<CaveStereoRig>() != null)
        {
            Debug.Log("[双目] 场景内已有 CaveStereoRig 接管立体切换（F2），SBS 组件不挂载");
            return;
        }
        var scene = SceneManager.GetActiveScene();
        XROrigin origin = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            origin = root.GetComponentInChildren<XROrigin>(true);
            if (origin != null) break;
        }
        var target = origin != null && origin.Camera != null ? origin.Camera : Camera.main;
        if (target == null) return;
        var existing = FindFirstObjectByType<StereoSBS>();
        if (existing != null)
        {
            if (existing.transform == target.transform) return;
            Destroy(existing); // 残留在旧场景相机上，主动转移
        }
        target.gameObject.AddComponent<StereoSBS>();
    }

    static void BootstrapCheck()
    {
        if (FindFirstObjectByType<StereoSBS>() != null) return;
        var origin = FindFirstObjectByType<XROrigin>();
        var target = origin != null && origin.Camera != null ? origin.Camera : Camera.main;
        if (target != null) target.gameObject.AddComponent<StereoSBS>();
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.f2Key.wasPressedThisFrame && !caveRigTakesOver)
        {
            StereoOn = !StereoOn;
            Debug.Log("[双目] " + (StereoOn ? "开启左右分屏" : "关闭（恢复单屏）") + "（F2 切换）");
        }
        if (kb != null && kb.leftBracketKey.wasPressedThisFrame)
        {
            ipd = Mathf.Clamp(ipd - 0.002f, 0.05f, 0.08f);
            Debug.Log($"[双目] 瞳距 {ipd * 1000:F0} mm");
        }
        if (kb != null && kb.rightBracketKey.wasPressedThisFrame)
        {
            ipd = Mathf.Clamp(ipd + 0.002f, 0.05f, 0.08f);
            Debug.Log($"[双目] 瞳距 {ipd * 1000:F0} mm");
        }
        if (kb != null && kb.semicolonKey.wasPressedThisFrame)
        {
            Flip180 = !Flip180;
            ApplyFlip();
            Debug.Log("[双目] 画面" + (Flip180 ? "已旋转 180°（倒像补偿开）" : "恢复正向"));
        }
        if (head == null || !head) setup = false;   // 转场后相机失效，重新绑
        if (StereoOn && !setup) Setup();
        if (!StereoOn && setup) Teardown();
        if (setup && !Mathf.Approximately(appliedIpd, ipd))
        {
            if (leftEye != null) leftEye.transform.localPosition = new Vector3(-ipd / 2f, 0, 0);
            if (rightEye != null) rightEye.transform.localPosition = new Vector3(ipd / 2f, 0, 0);
            appliedIpd = ipd;
        }
    }

    void OnBeforeRender()
    {
        // 相机被驱动脚本改过位置(重置到未偏移位姿)时兜底重建
        if (setup && (head == null || !head))
        {
            setup = false;
            if (StereoOn) Setup();
        }
    }

    void OnSceneLoaded(Scene loadedScene, LoadSceneMode mode)
    {
        // A staged additive load does not change the active view.
        if (mode == LoadSceneMode.Additive && loadedScene != SceneManager.GetActiveScene()) return;
        caveRigTakesOver = FindFirstObjectByType<CaveStereoRig>() != null;
        // 必须先 Teardown 再允许重建：之前只置 setup=false 会让旧眼睛残留，
        // 重建时把已被置 0 的 cullingMask 当成 originalMask 抄给新眼睛（整屏只剩背景纯蓝）
        Teardown();
        setup = false;
    }

    void Setup()
    {
        // 真头显接入让位；场景里放了 CaveStereoRig 也让位（同一 F2 开关的另一种立体实现）
        if (setup || caveRigTakesOver || XRSettings.isDeviceActive) return;
        var origin = FindFirstObjectByType<XROrigin>();
        head = origin != null && origin.Camera != null ? origin.Camera : Camera.main;
        if (head == null) return;

        // 防御：相机上若还残留上次 Setup 的眼睛（场景切换/重复挂载时序导致），先清理
        if (leftEye != null || rightEye != null) Teardown();
        foreach (var c in head.GetComponentsInChildren<Camera>(true))
        {
            if (c != head && (c.name == "LeftEye" || c.name == "RightEye"))
                Destroy(c.gameObject);
        }
        int mask = head.cullingMask;
        // cullingMask 已是 0 说明相机被未清理的上一次 Setup 改过，不能把 0 当原始遮罩，
        // 否则新眼睛也会复制到 0，场景只剩主相机背景（纯蓝）
        originalMask = mask != 0 ? mask : ~0;

        leftEye = MakeEye("LeftEye", new Rect(0f, 0f, 0.5f, 1f), -ipd / 2f);
        rightEye = MakeEye("RightEye", new Rect(0.5f, 0f, 0.5f, 1f), ipd / 2f);
        head.cullingMask = 0;   // 主相机只画背景(天空盒), 场景几何由两只眼睛画
        ApplyFlip();
        setup = true;
        appliedIpd = ipd;
        Debug.Log($"[双目] SBS 已开启：左右眼各半屏, 瞳距 {ipd * 1000:F0}mm（真 VR 头显接入时会自动让位）");
    }

    Camera MakeEye(string name, Rect rect, float xLocal)
    {
        var go = new GameObject(name);
        var cam = go.AddComponent<Camera>();
        cam.CopyFrom(head);                 // 复制 FOV/裁剪/背景/遮罩/URP 设置
        cam.rect = rect;
        cam.clearFlags = CameraClearFlags.Depth;   // 保留主相机的背景颜色, 只清深度
        cam.depth = head.depth + 1f;
        var src = head.GetUniversalAdditionalCameraData();
        var dst = cam.GetUniversalAdditionalCameraData();
        dst.renderType = src.renderType;
        dst.renderPostProcessing = src.renderPostProcessing;
        dst.renderShadows = src.renderShadows;
        // 该版本 URP 的渲染器索引是私有字段, 反射读取; 拿不到就用默认渲染器(兜底)
        try
        {
            var f = src.GetType().GetField("m_RendererIndex",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var idx = f?.GetValue(src);
            if (idx is int i && i >= 0) dst.SetRenderer(i);
        }
        catch { /* 回退默认渲染器 */ }
        go.transform.SetParent(head.transform, false);
        go.transform.localPosition = new Vector3(xLocal, 0, 0);
        return cam;
    }

    // 眼镜光学倒像/装反补偿：把每只眼睛的渲染绕视线轴整体转 180°
    void ApplyFlip()
    {
        if (leftEye == null || rightEye == null) return;
        var roll = Flip180 ? Quaternion.Euler(0f, 0f, 180f) : Quaternion.identity;
        leftEye.transform.localRotation = roll;
        rightEye.transform.localRotation = roll;
    }

    void Teardown()
    {
        if (!setup) return;
        if (leftEye != null) Destroy(leftEye.gameObject);
        if (rightEye != null) Destroy(rightEye.gameObject);
        if (head != null && originalMask != 0) head.cullingMask = originalMask;
        leftEye = rightEye = null;
        setup = false;
        Debug.Log("[双目] 已恢复单屏渲染");
    }
}
