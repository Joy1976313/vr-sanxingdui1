using UnityEngine;

[ExecuteAlways, RequireComponent(typeof(Camera))]
public sealed class RoomLook : MonoBehaviour
{
    public Texture2D agxLut;
    public Shader imageShader;
    public Vector2Int outputSize;
    [Range(-4,4)] public float exposure;
    [Range(0,1)] public float bloom = .34f;
    public Vector4 volume = new(.054f,.069f,.66f,.39f);
    private Material material;

    private void OnEnable()
    {
        var camera = GetComponent<Camera>();
        camera.depthTextureMode |= DepthTextureMode.Depth;
        if (outputSize.x>0 && outputSize.y>0)
            camera.aspect=(float)outputSize.x/outputSize.y;
    }

    private void OnDisable()
    {
        if (material == null) return;
        if (Application.isPlaying) Destroy(material);
        else DestroyImmediate(material);
    }

    private void OnRenderImage(RenderTexture src, RenderTexture dest)
    {
        if (agxLut == null || imageShader == null)
        {
            Graphics.Blit(src,dest);
            return;
        }
        if (material == null) material = new Material(imageShader) { hideFlags = HideFlags.HideAndDontSave };
        var camera = GetComponent<Camera>();
        var t = camera.transform;
        float dy = Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f);
        material.SetTexture("_ViewLut", agxLut);
        material.SetFloat("_Exposure", exposure);
        material.SetFloat("_Bloom", bloom);
        material.SetFloat("_CameraFar",camera.farClipPlane);
        material.SetFloat("_UseGeometryAlpha",
            src.format==RenderTextureFormat.ARGBHalf || src.format==RenderTextureFormat.ARGBFloat ? 1 : 0);
        material.SetVector("_VolumeParameters", volume);
        material.SetVector("_Origin", t.position);
        material.SetVector("_CameraForward", t.forward);
        material.SetVector("_CameraRight", new Vector4(t.right.x,t.right.y,t.right.z,dy*camera.aspect));
        material.SetVector("_CameraUp", new Vector4(t.up.x,t.up.y,t.up.z,dy));
        Graphics.Blit(src,dest,material);
    }
}
