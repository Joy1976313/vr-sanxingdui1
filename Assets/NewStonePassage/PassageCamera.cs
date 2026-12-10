using UnityEngine;

[ExecuteAlways, RequireComponent(typeof(Camera))]
public sealed class PassageCamera : MonoBehaviour
{
    public Shader filmic;
    public float exposure = 0.06f;
    [Range(0, 1)] public float halo = 0.14f;
    public Vector2 shift = new Vector2(0, .008f);
    public float aspect = 9f / 16;
    [Range(0, .15f)] public float rearHazeDensity = .046f;
    public Color rearHazeColor = new Color(.18f, .21f, .16f);
    public Vector3 rearHazeCenter = new Vector3(0, 2.03f, 14.53f);
    public Vector3 rearHazeSize = new Vector3(2.22f, 3.17f, 5.42f);
    Material effect;

    void OnPreCull() => ApplyProjection();

    public void ApplyProjection()
    {
        Camera cam = GetComponent<Camera>();
        cam.aspect = aspect;
        cam.depthTextureMode |= DepthTextureMode.Depth;
        Matrix4x4 projection = Matrix4x4.Perspective(cam.fieldOfView, aspect, cam.nearClipPlane, cam.farClipPlane);
        projection.m02 = -2 * shift.x;
        projection.m12 = -2 * shift.y;
        cam.projectionMatrix = projection;
    }

    void OnRenderImage(RenderTexture source, RenderTexture target)
    {
        if (!filmic)
        {
            Graphics.Blit(source, target);
            return;
        }
        if (!effect) effect = new Material(filmic) { hideFlags = HideFlags.HideAndDontSave };
        effect.SetFloat("_Exposure", exposure);
        effect.SetFloat("_Halo", halo);
        Camera cam = GetComponent<Camera>();
        float spread = Mathf.Tan(cam.fieldOfView * Mathf.Deg2Rad * .5f);
        effect.SetVector("_RayRight", transform.right * (spread * aspect));
        effect.SetVector("_RayUp", transform.up * spread);
        effect.SetVector("_RayForward", transform.forward);
        effect.SetVector("_LensShift", new Vector4(shift.x, shift.y, 0, 0));
        effect.SetVector("_FogMin", rearHazeCenter - rearHazeSize * .5f);
        effect.SetVector("_FogMax", rearHazeCenter + rearHazeSize * .5f);
        effect.SetVector("_FogColor", (Vector4)rearHazeColor);
        effect.SetFloat("_FogDensity", rearHazeDensity);
        Graphics.Blit(source, target, effect);
    }

    void OnDisable()
    {
        if (effect) DestroyImmediate(effect);
        if (TryGetComponent(out Camera cam)) cam.ResetProjectionMatrix();
    }
}
