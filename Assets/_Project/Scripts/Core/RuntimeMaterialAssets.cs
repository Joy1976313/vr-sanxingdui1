using System;
using UnityEngine;

/// <summary>
/// 运行时需用的材质统一走 Resources 导入资产（Assets/Resources/*.mat，均为 URP/Lit——
/// 本项目唯一在所有管线下都验证正常的 shader，光束/光环靠 HDR 自发光出效果）。
/// 背景：URP/Unlit（无论导入还是 Shader.Find 现建）在本项目原全局管线（Performance URP Config）
/// 下渲染成粉紫，Temple URP 管线下正常；全局默认管线已改为 Temple URP 同款资产，
/// 本助手再兜底只用 Lit。新增现建材质一律走这条路径，勿再 Shader.Find URP 内置 shader。
/// </summary>
public static class RuntimeMaterialAssets
{
    const string BeamGoldPath = "BeamGold";
    const string MirrorSelectRingPath = "MirrorSelectRing";
    const string DebugStaffGoldPath = "DebugStaffGold";

    static Material beamGold, mirrorSelectRing, debugStaffGold;

    /// <summary>金杖光束/太阳井光路：URP/Lit + HDR 金色自发光。</summary>
    public static Material BeamGold => Loaded(ref beamGold, BeamGoldPath, m => m.SetColor("_BaseColor", new Color(1.8f, .95f, .20f)));

    /// <summary>滑镜选中光环：URP/Lit 金色（独立资产，脉冲改色走 PropertyBlock，不污染光束）。</summary>
    public static Material MirrorSelectRing => Loaded(ref mirrorSelectRing, MirrorSelectRingPath, m => m.SetColor("_BaseColor", new Color(1.6f, 1f, .3f)));

    /// <summary>跳关补发的调试占位杖：URP/Lit 金色金属。</summary>
    public static Material DebugStaffGold => Loaded(ref debugStaffGold, DebugStaffGoldPath, m =>
    {
        m.SetColor("_BaseColor", new Color(.85f, .66f, .22f));
        m.SetFloat("_Metallic", .8f);
        m.SetFloat("_Smoothness", .55f);
    });

    // 一律用 URP/Lit（本项目唯一在所有管线下都验证正常的 shader）；
    // URP/Unlit 及"Shader.Find 现建 URP 内置 shader"在本项目部分管线下会粉紫。
    const string FallbackShader = "Universal Render Pipeline/Lit";

    static Material Loaded(ref Material cache, string resource, Action<Material> setup)
    {
        if (cache != null) return cache;
        cache = Resources.Load<Material>(resource);
        if (cache != null)
        {
            Debug.Log($"[材质] {resource}: 已加载导入资产 (shader={cache.shader?.name})");
            return cache;
        }
        var shader = Shader.Find(FallbackShader);
        if (shader == null) return null;
        cache = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        setup(cache);
        Debug.LogWarning($"[材质] {resource}: Resources 加载失败，已回退运行时现建（可能粉紫）——检查 Assets/Resources/{resource}.mat");
        return cache;
    }
}
