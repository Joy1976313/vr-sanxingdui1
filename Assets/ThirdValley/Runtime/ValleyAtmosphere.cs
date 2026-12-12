using UnityEngine;

[ExecuteAlways]
[RequireComponent(typeof(Camera))]
public sealed class ValleyAtmosphere : MonoBehaviour
{
    public Shader atmosphereShader;
    public Texture3D density;
    public Texture2D agxAtlas;
    public Vector3 minimum;
    public Vector3 maximum;
    [Range(0,3)] public float cloudDensity = 1.0f;
    [Range(0,3)] public float seaDensity = 1.0f;
    [Range(0,1)] public float aerialPerspective = 0.59f;
    [Range(0,1)] public float bloom = 0.28f;
    [Range(.1f,3)] public float exposure = 1.0f;
    [Range(0,2)] public float cloudBrightness = 1.0f;
    [Range(0,2)] public float cloudColorStrength = 1.0f;
    public Color cloudColor = new Color(.25f,.30f,.42f,1);
    Material material;
    Camera shot;

    void OnEnable()
    {
        shot = GetComponent<Camera>();
        shot.depthTextureMode |= DepthTextureMode.Depth;
    }

    void OnDisable()
    {
        if (material) {
            if (Application.isPlaying) Destroy(material);
            else DestroyImmediate(material);
        }
    }

    void OnRenderImage(RenderTexture source, RenderTexture dest)
    {
        if (!density || !agxAtlas || !atmosphereShader || !atmosphereShader.isSupported) {
            Graphics.Blit(source,dest);
            return;
        }
        if (!material) {
            material = new Material(atmosphereShader) { hideFlags = HideFlags.HideAndDontSave };
        }
        if (!shot) OnEnable();
        var scaleY = Mathf.Tan(shot.fieldOfView * Mathf.Deg2Rad * .5f);
        material.SetVector("_RayForward",transform.forward);
        material.SetVector("_RayRight",transform.right * scaleY * shot.aspect);
        material.SetVector("_RayUp",transform.up * scaleY);
        material.SetVector("_Origin",transform.position);
        material.SetVector("_MinWorld",minimum);
        material.SetVector("_MaxWorld",maximum);
        material.SetTexture("_FogGrid",density);
        material.SetTexture("_Agx",agxAtlas);
        material.SetVector("_Settings",new Vector4(seaDensity,cloudDensity,aerialPerspective,cloudBrightness));
        material.SetVector("_Finish",new Vector4(bloom,exposure,shot.farClipPlane,cloudColorStrength));
        material.SetColor("_CloudColor",cloudColor);

        var withFog = RenderTexture.GetTemporary(source.width,source.height,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
        var blur = RenderTexture.GetTemporary(Mathf.Max(2,source.width/4),Mathf.Max(2,source.height/4),
            0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
        blur.filterMode = FilterMode.Bilinear;
        Graphics.Blit(source,withFog,material,0);
        Graphics.Blit(withFog,blur,material,1);
        material.SetTexture("_BloomTex",blur);
        Graphics.Blit(withFog,dest,material,2);
        RenderTexture.ReleaseTemporary(blur);
        RenderTexture.ReleaseTemporary(withFog);
    }
}

