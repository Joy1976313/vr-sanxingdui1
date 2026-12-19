using System;
using UnityEngine;

/// <summary>Loads the shared gold effect and fallback staff materials from Resources.</summary>
public static class RuntimeMaterialAssets
{
    const string BeamGoldPath = "BeamGold";
    const string MirrorSelectRingPath = "MirrorSelectRing";
    const string DebugStaffGoldPath = "DebugStaffGold";

    static Material beamGold, mirrorSelectRing, debugStaffGold;

    public static Material BeamGold => Loaded(ref beamGold, BeamGoldPath,
        material => material.SetColor("_BaseColor", new Color(1.8f, .95f, .20f)));

    public static Material MirrorSelectRing => Loaded(ref mirrorSelectRing, MirrorSelectRingPath,
        material => material.SetColor("_BaseColor", new Color(1.6f, 1f, .3f)));

    public static Material DebugStaffGold => Loaded(ref debugStaffGold, DebugStaffGoldPath, material =>
    {
        material.SetColor("_BaseColor", new Color(.53f, .32f, .115f));
        material.SetFloat("_ShadeWeight", 1f);
    });

    const string FallbackShader = "Sanxingdui/Solar Gold";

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
        Debug.LogWarning($"[材质] {resource}: Resources 加载失败，已使用同一着色器创建备用材质——检查 Assets/Resources/{resource}.mat");
        return cache;
    }
}
