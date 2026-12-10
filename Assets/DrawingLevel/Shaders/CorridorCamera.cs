using System.Linq;
using UnityEngine;

[ExecuteAlways]
[RequireComponent(typeof(Camera))]
public sealed class CorridorCamera : MonoBehaviour
{
    public Shader atmosphere;
    public Texture2D blenderAgx;
    public Light[] candleSources;
    public Light[] floorSources;
    [Range(0, .12f)] public float density = .018f;
    [Range(0, 2)] public float scatter = .62f;
    [Range(0, 1)] public float bloom = .23f;
    [Range(-3, 3)] public float exposureStops = 0f;
    [Range(0, 2)] public float floorReflection = .53f;
    [Tooltip("Reset to zero to relight PBR materials under the editable Unity lights.")]
    [Range(0, 1)] public float bakedLighting = 1f;
    public Renderer[] sceneRenderers;
    Material compositor;
    MaterialPropertyBlock lightingMix;
    float appliedMix = -1;
    readonly Vector4[] scatterPosition = new Vector4[16];
    readonly Vector4[] scatterColor = new Vector4[16];
    readonly Vector4[] specPosition = new Vector4[16];
    readonly Vector4[] specColor = new Vector4[16];

    void OnEnable()
    {
        GetComponent<Camera>().depthTextureMode |= DepthTextureMode.Depth;
        appliedMix = -1;
    }
    void OnDisable()
    {
        if (compositor != null)
        {
            if (Application.isPlaying) Destroy(compositor);
            else DestroyImmediate(compositor);
        }
        appliedMix = -1;
    }
    void OnPreCull()
    {
        int count = Pack(floorSources, specPosition, specColor, floorReflection*21f);
        Shader.SetGlobalInt("_CorridorSpecCount",count);
        Shader.SetGlobalVectorArray("_CorridorSpecLights",specPosition);
        Shader.SetGlobalVectorArray("_CorridorSpecColors",specColor);
        if (Mathf.Abs(bakedLighting-appliedMix) < 0.0001f || sceneRenderers == null) return;
        lightingMix ??= new MaterialPropertyBlock();
        foreach (var r in sceneRenderers)
        {
            if (!r) continue;
            r.GetPropertyBlock(lightingMix);
            lightingMix.SetFloat("_BakeMix",bakedLighting);
            r.SetPropertyBlock(lightingMix);
        }
        appliedMix=bakedLighting;
    }
    static int Pack(Light[] sources, Vector4[] positions, Vector4[] colors, float gain)
    {
        int i=0;
        if (sources == null) return 0;
        foreach (Light l in sources)
        {
            if (!l || !l.enabled || !l.gameObject.activeInHierarchy) continue;
            Vector3 p=l.transform.position;
            positions[i]=new Vector4(p.x,p.y,p.z,l.intensity*gain);
            Color c=l.color;
            colors[i]=new Vector4(c.r,c.g,c.b,1);
            if (++i==positions.Length) break;
        }
        return i;
    }
    void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        if (!atmosphere || !atmosphere.isSupported || !blenderAgx)
        {
            Graphics.Blit(source, destination);
            return;
        }
        if (!compositor)
            compositor=new Material(atmosphere){hideFlags=HideFlags.HideAndDontSave};
        var camera=GetComponent<Camera>();
        float spread=Mathf.Tan(.5f*camera.fieldOfView*Mathf.Deg2Rad);
        compositor.SetTexture("_Lut",blenderAgx);
        compositor.SetVector("_CameraOrigin",transform.position);
        compositor.SetVector("_CameraForward",transform.forward);
        compositor.SetVector("_CameraRight",transform.right*spread*camera.aspect);
        compositor.SetVector("_CameraUp",transform.up*spread);
        compositor.SetFloat("_Density",density);
        compositor.SetFloat("_ScatterStrength",scatter);
        compositor.SetFloat("_ExposureStops",exposureStops);
        compositor.SetFloat("_BloomStrength",bloom);
        compositor.SetInt("_ScatterCount",Pack(candleSources,scatterPosition,scatterColor,.36f));
        compositor.SetVectorArray("_ScatterLights",scatterPosition);
        compositor.SetVectorArray("_ScatterColors",scatterColor);
        int w=Mathf.Max(32,source.width/4),h=Mathf.Max(32,source.height/4);
        RenderTexture a=RenderTexture.GetTemporary(w,h,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
        RenderTexture b=RenderTexture.GetTemporary(w,h,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
        a.filterMode=b.filterMode=FilterMode.Bilinear;
        Graphics.Blit(source,a,compositor,0);
        compositor.SetVector("_BlurStep",new Vector4(1.4f/w,0,0,0));
        Graphics.Blit(a,b,compositor,1);
        compositor.SetVector("_BlurStep",new Vector4(0,1.4f/h,0,0));
        Graphics.Blit(b,a,compositor,1);
        compositor.SetTexture("_GlowTex",a);
        Graphics.Blit(source,destination,compositor,2);
        RenderTexture.ReleaseTemporary(b);
        RenderTexture.ReleaseTemporary(a);
    }
}


