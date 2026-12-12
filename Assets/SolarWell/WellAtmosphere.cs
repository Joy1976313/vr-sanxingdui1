using UnityEngine;

[ExecuteAlways, RequireComponent(typeof(Camera))]
public sealed class WellAtmosphere : MonoBehaviour
{
    public Shader gradeShader;
    [Range(-3,3)] public float exposure = 0.20f;
    [Range(0,0.14f)] public float density = 0.017f;
    [Range(0,3)] public float directionalGlow = 0.9f;
    public Color scatteredLight = new Color(0.47f,0.35f,0.22f);
    public Vector3 shotExposure = Vector3.zero;
    Material material;
    Camera view;

    void OnEnable()
    {
        view=GetComponent<Camera>();
        view.depthTextureMode |= DepthTextureMode.Depth;
    }

    void OnDisable()
    {
        if (material == null) return;
        if (Application.isPlaying) Destroy(material);
        else DestroyImmediate(material);
    }

    void OnRenderImage(RenderTexture source,RenderTexture destination)
    {
        if (gradeShader == null)
        {
            Graphics.Blit(source,destination);
            return;
        }
        if (material == null) material=new Material(gradeShader) { hideFlags=HideFlags.HideAndDontSave };
        material.SetVector("_Grade",new Vector4(exposure,density,directionalGlow,0));
        material.SetVector("_Air",new Vector4(scatteredLight.r,scatteredLight.g,scatteredLight.b,1));
        material.SetVector("_ShotExposure",shotExposure);
        material.SetVector("_Eye",transform.position);
        material.SetVector("_Direction",transform.forward);
        material.SetVector("_R00",view.ViewportPointToRay(new Vector3(0,0,0)).direction);
        material.SetVector("_R10",view.ViewportPointToRay(new Vector3(1,0,0)).direction);
        material.SetVector("_R01",view.ViewportPointToRay(new Vector3(0,1,0)).direction);
        material.SetVector("_R11",view.ViewportPointToRay(new Vector3(1,1,0)).direction);
        Graphics.Blit(source,destination,material);
    }
}
