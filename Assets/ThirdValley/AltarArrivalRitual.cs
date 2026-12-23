using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 第三山谷·东祭台到达仪式：
/// 玩家带着神鸟抵达石阶底面所在的东侧平台(而非踏上祭台)时触发一次——
/// 凤凰雕像亮起金色边缘光、祭台暖金点光渐亮、金色光带脉冲、火盆灯焰增强，并弹出仪式字幕。
/// 仪式结束后保持微光呼吸，作为"神鸟归处已苏醒"的提示。
/// 由 ValleyFlight 在玩家落地判定到东侧平台时调用 Begin()；幂等。
/// </summary>
public sealed class AltarArrivalRitual : MonoBehaviour
{
    [Header("演出")]
    [SerializeField, Tooltip("光华渐起时长(秒)")]
    private float riseSeconds = 2.2f;
    [SerializeField, Tooltip("字幕")]
    private string arrivalCaption = "东祭台 · 神鸟归处\n凤凰雕像感应到神鸟，光华渐起……";

    [Header("凤凰轮廓光")]
    [SerializeField] private Color glowColor = new Color(1f, .72f, .28f);
    [SerializeField, Range(.5f, 8f)] private float rimPower = 2.6f;
    [SerializeField] private float rimStrength = .55f;

    [Header("祭台点光")]
    [SerializeField] private float altarLightIntensity = 3.6f;
    [SerializeField] private float altarLightRange = 24f;
    [SerializeField] private Vector3 altarLightOffset = new Vector3(0f, -.4f, -2.0f);

    [Header("原有灯光/光带增强")]
    [SerializeField] private float filamentBoost = .35f;
    [SerializeField] private float brazierBoost = .32f;

    private readonly List<Renderer> phoenixRenderers = new List<Renderer>();
    private readonly List<Material[]> originalMaterials = new List<Material[]>();
    private readonly List<(Light light, float baseIntensity)> brazierLights = new List<(Light, float)>();
    private readonly List<Renderer> filamentRenderers = new List<Renderer>();
    private readonly List<Color> filamentBaseColors = new List<Color>();
    private MaterialPropertyBlock block;
    private Material rimMaterial;
    private Light altarLight;
    private bool started;
    private float elapsed;

    /// <summary>由 ValleyFlight 在玩家到达东侧平台(石阶底面所在平台)时调用；幂等。</summary>
    public void Begin()
    {
        if (started) return;
        started = true;
        elapsed = 0f;
        CollectReferences();
        BuildGlow();
        StartCoroutine(CampaignReturn.Show(arrivalCaption, riseSeconds + 2.4f));
        Debug.Log("[祭台仪式] 玩家到达东侧平台——神鸟归处·祭台苏醒");
    }

    private void CollectReferences()
    {
        var scene = gameObject.scene;
        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var rd in root.GetComponentsInChildren<Renderer>(true))
            {
                if (rd.name.IndexOf("great bronze phoenix", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    phoenixRenderers.Add(rd);
                else if (rd.name.StartsWith("Sanctuary approach", System.StringComparison.Ordinal))
                    filamentRenderers.Add(rd);
            }
            foreach (var l in root.GetComponentsInChildren<Light>(true))
            {
                if (l.name.IndexOf("fire bounce", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    brazierLights.Add((l, l.intensity));
            }
        }
    }

    private void BuildGlow()
    {
        var shader = Shader.Find("Shader Graphs/Unlit_Fresnel");   // XRI Starter Assets 自带(同 GuardianCtrl)
        if (shader != null && phoenixRenderers.Count > 0)
        {
            rimMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            rimMaterial.SetColor("_BaseColor", Color.clear);       // 主体透明, 只亮轮廓
            rimMaterial.SetColor("_RimColor", Color.black);
            rimMaterial.SetFloat("_RimPower", rimPower);
            foreach (var r in phoenixRenderers)
            {
                var origin = r.sharedMaterials;
                originalMaterials.Add(origin);
                var withRim = new Material[origin.Length + 1];
                origin.CopyTo(withRim, 0);
                withRim[origin.Length] = rimMaterial;
                r.sharedMaterials = withRim;
            }
        }

        if (phoenixRenderers.Count > 0)
        {
            var b = phoenixRenderers[0].bounds;
            for (int i = 1; i < phoenixRenderers.Count; i++) b.Encapsulate(phoenixRenderers[i].bounds);
            var go = new GameObject("神鸟祭台·苏醒金光");
            go.transform.SetParent(transform, false);
            go.transform.position = b.center + altarLightOffset;
            altarLight = go.AddComponent<Light>();
            altarLight.type = LightType.Point;
            altarLight.color = glowColor;
            altarLight.range = altarLightRange;
            altarLight.intensity = 0f;
            altarLight.shadows = LightShadows.None;
        }

        block = new MaterialPropertyBlock();
        foreach (var r in filamentRenderers)
        {
            Color baseColor = Color.white;
            if (r.sharedMaterial != null && r.sharedMaterial.HasProperty("_BaseColor"))
                baseColor = r.sharedMaterial.GetColor("_BaseColor");
            filamentBaseColors.Add(baseColor);
        }
    }

    private void Update()
    {
        if (!started) return;
        elapsed += Time.deltaTime;

        // 渐起 → 呼吸微光
        float k = elapsed < riseSeconds
            ? Mathf.SmoothStep(0f, 1f, elapsed / riseSeconds)
            : .9f + .1f * Mathf.Cos((elapsed - riseSeconds) * 1.6f);

        if (rimMaterial != null)
            rimMaterial.SetColor("_RimColor", new Color(glowColor.r * k * rimStrength, glowColor.g * k * rimStrength, glowColor.b * k * rimStrength, 1f));
        if (altarLight != null)
            altarLight.intensity = altarLightIntensity * k;

        foreach (var (light, baseIntensity) in brazierLights)
            if (light != null) light.intensity = baseIntensity * (1f + brazierBoost * k);

        for (int i = 0; i < filamentRenderers.Count; i++)
        {
            var r = filamentRenderers[i];
            if (r == null) continue;
            var c = filamentBaseColors[i];
            float s = 1f + filamentBoost * k;
            block.SetColor("_BaseColor", new Color(c.r * s, c.g * s, c.b * s, c.a));
            r.SetPropertyBlock(block);
        }
    }

    private void OnDisable()
    {
        // 还原现场(切场景/停止 Play 时)
        for (int i = 0; i < phoenixRenderers.Count && i < originalMaterials.Count; i++)
            if (phoenixRenderers[i] != null) phoenixRenderers[i].sharedMaterials = originalMaterials[i];
        phoenixRenderers.Clear();
        originalMaterials.Clear();
        if (rimMaterial != null) Destroy(rimMaterial);
        rimMaterial = null;
        if (altarLight != null) Destroy(altarLight.gameObject);
        altarLight = null;
        foreach (var (light, baseIntensity) in brazierLights)
            if (light != null) light.intensity = baseIntensity;
        brazierLights.Clear();
        foreach (var r in filamentRenderers)
            if (r != null) r.SetPropertyBlock(null);
        filamentRenderers.Clear();
        filamentBaseColors.Clear();
    }
}
