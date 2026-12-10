using UnityEngine;
using UnityEngine.Rendering;
public sealed class SunTempleRendering : MonoBehaviour
{
    RenderPipelineAsset graphics, quality;
    Material controllerMaterial;
    void OnEnable()
    {
        graphics = GraphicsSettings.defaultRenderPipeline;
        quality = QualitySettings.renderPipeline;
        QualitySettings.renderPipeline = null;
        GraphicsSettings.defaultRenderPipeline = null;
        controllerMaterial = new Material(Shader.Find("Standard")) { color = new Color(.74f,.72f,.67f), hideFlags = HideFlags.DontSave };
        ApplyControllerMaterials();
    }
    System.Collections.IEnumerator Start()
    {
        yield return null;
        ApplyControllerMaterials();
        yield return new WaitForSeconds(.5f);
        ApplyControllerMaterials();
    }
    void ApplyControllerMaterials()
    {
        foreach (var mesh in GetComponentsInChildren<Renderer>(true))
        {
            if (!(mesh is MeshRenderer) && !(mesh is SkinnedMeshRenderer)) continue;
            var materials = mesh.sharedMaterials;
            for (int i=0; i<materials.Length; i++)
            {
                var source = materials[i];
                if (source) materials[i] = controllerMaterial;
            }
            mesh.sharedMaterials = materials;
        }
    }
    void OnDisable()
    {
        GraphicsSettings.defaultRenderPipeline = graphics;
        QualitySettings.renderPipeline = quality;
        if (controllerMaterial) Destroy(controllerMaterial);
    }
}
