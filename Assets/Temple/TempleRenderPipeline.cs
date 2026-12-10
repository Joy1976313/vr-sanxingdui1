using UnityEngine;
using UnityEngine.Rendering;

[DisallowMultipleComponent]
public sealed class TempleRenderPipeline : MonoBehaviour
{
    [SerializeField] private RenderPipelineAsset templePipeline;
    private RenderPipelineAsset previousPipeline;

    private void OnEnable()
    {
        previousPipeline = QualitySettings.renderPipeline;
        QualitySettings.renderPipeline = templePipeline;
    }

    private void OnDisable()
    {
        if (QualitySettings.renderPipeline == templePipeline)
            QualitySettings.renderPipeline = previousPipeline;
    }
}
