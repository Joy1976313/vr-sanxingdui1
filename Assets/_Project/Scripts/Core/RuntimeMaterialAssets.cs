using System;
using UnityEngine;

/// <summary>
/// 运行时需用的材质统一走 Resources 导入资产（Assets/Resources/*.mat），
/// 不再 Shader.Find + new Material 现建：URP 内置 shader 的运行时现建材质
/// 在本项目部分管线下会渲染成粉紫（变体缺失），导入资产与场景材质同一加载路径、无此问题
/// （自定义 Shader Graph 经 Shader.Find 现建不受影响，如 BronzeGaze 的符环）。
/// </summary>
public static class RuntimeMaterialAssets
{
    const string BeamGoldPath = "BeamGold";
    const string MirrorSelectRingPath = "MirrorSelectRing";
    const string DebugStaffGoldPath = "DebugStaffGold";

    static Material beamGold, mirrorSelectRing, debugStaffGold;

    /// <summary>金杖光束/太阳井光路：URP/Unlit HDR 金色。</summary>
    public static Material BeamGold => Loaded(ref beamGold, BeamGoldPath,
        "Universal Render Pipeline/Unlit", m => m.SetColor("_BaseColor", new Color(1.8f, .95f, .20f)));

    /// <summary>滑镜选中光环：URP/Unlit 金色（独立资产，脉冲改色走 PropertyBlock，不污染光束）。</summary>
    public static Material MirrorSelectRing => Loaded(ref mirrorSelectRing, MirrorSelectRingPath,
        "Universal Render Pipeline/Unlit", m => m.SetColor("_BaseColor", new Color(1.6f, 1f, .3f)));

    /// <summary>跳关补发的调试占位杖：URP/Lit 金色金属。</summary>
    public static Material DebugStaffGold => Loaded(ref debugStaffGold, DebugStaffGoldPath,
        "Universal Render Pipeline/Lit", m =>
        {
            m.SetColor("_BaseColor", new Color(.85f, .66f, .22f));
            m.SetFloat("_Metallic", .8f);
            m.SetFloat("_Smoothness", .55f);
        });

    static Material Loaded(ref Material cache, string resource, string fallbackShader, Action<Material> setup)
    {
        if (cache != null) return cache;
        cache = Resources.Load<Material>(resource);
        if (cache == null)
        {
            var shader = Shader.Find(fallbackShader);
            if (shader == null) return null;
            cache = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            setup(cache);
        }
        return cache;
    }
}
