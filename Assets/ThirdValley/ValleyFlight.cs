using System.Collections;
using System.Collections.Generic;
using UnityEngine.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.XR;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Jump;

[DefaultExecutionOrder(-10000)]
public sealed class ValleyFlight : MonoBehaviour
{
    [SerializeField] Transform player;
    [SerializeField] CharacterController body;
    [SerializeField] Vector3[] landings;
    [SerializeField] Text instructions;
    bool flyWasHeld;
    LocomotionProvider[] locomotion;
    Font font;
    int platform;
    bool airborne;
    CampaignTool bird;
    readonly List<GameObject> dormantRoots = new();

    public int CurrentPlatform => platform;

    /// <summary>调试跳关用：把飞行进度直接设到第 index 座圆台（配合 DebugSkipTool 传送圆台点位）。</summary>
    public void DebugSetPlatform(int index) => platform = Mathf.Clamp(index, 0, Mathf.Max(0, landings.Length - 1));
    public bool IsFlying => airborne;
    public Vector3 Landing(int index) => landings[index];

    public void Configure(Transform rig, CharacterController collider, Vector3[] route, Text hint)
    {
        player = rig;
        body = collider;
        landings = route;
        instructions = hint;
    }

    void Awake()
    {
        if (ValleyGate.IsPreloading && SceneManager.GetActiveScene() != gameObject.scene)
        {
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                if (root == gameObject || !root.activeSelf) continue;
                dormantRoots.Add(root);
                root.SetActive(false);
            }
            enabled = false;
            return;
        }
        Initialize();
    }

    internal void ActivateValley()
    {
        foreach (var root in dormantRoots) root.SetActive(true);
        dormantRoots.Clear();
        Initialize();
        enabled = true;
    }

    private void Initialize()
    {
        var jump = player.GetComponentInChildren<JumpProvider>();
        if (jump) jump.enabled = false;
        locomotion = player.GetComponentsInChildren<LocomotionProvider>();
        font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei" }, 32);
        if(font) instructions.font = font;
        bird = CampaignTool.AddTo(GameObject.Find("神鸟 · 底部石台"),false);
        UpdateInstructions();
        StartCoroutine(CampaignReturn.Show("第三大关 · 悬空遗址\n抓起石板上的神鸟（桌面 E），再按空格或右手柄 A 起飞。", 4.4f));
    }

    void OnDestroy()
    {
        if(font) Destroy(font);
    }

    void Update()
    {
        bool pressed = Keyboard.current?.spaceKey.isPressed == true || WandLink.JumpPressed || RightPrimaryPressed();
        bool beginFlight = pressed && !flyWasHeld;
        flyWasHeld = pressed;
        if (airborne || !player) return;
        UpdateInstructions();
        if (player.position.y < landings[platform].y - 4)
        {
            MoveSafely(landings[platform] + Vector3.up * .08f);
            return;
        }
        if (!bird || !bird.InHand) return;
        if (beginFlight && platform == landings.Length - 1 &&
            Vector3.Distance(player.position, landings[platform]) <= 4f)
            CampaignReturn.Begin(CampaignReturn.Artifact.Bird);
        else if (beginFlight) TryFly();

    }

    static bool RightPrimaryPressed()
    {
        foreach (var device in InputSystem.devices)
        {
            if (!(device is XRController)) continue;
            var button = device.TryGetChildControl<ButtonControl>("primaryButton");
            if (button?.isPressed != true) continue;
            foreach (var usage in device.usages)
                if (usage == CommonUsages.RightHand) return true;
        }
        return false;
    }

    public bool TryFly()
    {
        if (!bird || !bird.InHand || airborne || platform >= landings.Length - 1 ||
            Vector3.Distance(player.position, landings[platform]) > 4f) return false;
        StartCoroutine(Fly());
        return true;
    }

    IEnumerator Fly()
    {
        airborne = true;
        UpdateInstructions();
        var enabled = new bool[locomotion.Length];
        for (int i = 0; i < locomotion.Length; i++)
        {
            enabled[i] = locomotion[i].enabled;
            locomotion[i].enabled = false;
        }

        Vector3 start = player.position;
        Vector3 end = landings[platform + 1] + Vector3.up * .08f;
        float duration = Mathf.Clamp(Vector3.Distance(start, end) / 6f, 2.4f, 5.4f);
        body.enabled = false;
        for (float elapsed = 0; elapsed < duration; elapsed += Time.deltaTime)
        {
            float t = Mathf.SmoothStep(0, 1, elapsed / duration);
            player.position = Arc(start,end,t);
            yield return null;
        }

        player.position = end;
        body.enabled = true;
        body.Move(Vector3.down * .45f);
        for (int i = 0; i < locomotion.Length; i++)
            locomotion[i].enabled = enabled[i];
        platform++;
        airborne = false;
        UpdateInstructions();
    }

    public static Vector3 Arc(Vector3 start, Vector3 end, float t) =>
        Vector3.Lerp(start, end, t) + Vector3.up * (Mathf.Sin(t * Mathf.PI) * 3.7f);

    void MoveSafely(Vector3 point)
    {
        body.enabled = false;
        player.position = point;
        body.enabled = true;
    }

    void UpdateInstructions()
    {
        instructions.text = airborne ? "正在飞向下一座圆台" : !bird || !bird.InHand ?
            "先抓起神鸟（桌面 E）" : platform == landings.Length - 1 ?
            "空格 / 右手柄 A：带神鸟返回大厅" : $"空格 / 右手柄 A：飞向下一座圆台   {platform + 1} / {landings.Length}";
    }
}







