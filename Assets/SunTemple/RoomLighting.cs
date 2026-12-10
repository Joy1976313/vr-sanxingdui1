using UnityEngine;

[ExecuteAlways]
public sealed class RoomLighting : MonoBehaviour
{
    [System.Serializable]
    public sealed class Source
    {
        public Light fixture;
        public Vector2 size;
        public int type;
        public bool rectangle;
        public float cone;
        public float radiantScale = 1;
    }

    public Source[] fixtures;
    public Vector4 tuning = new(1.04f,.80f,.009f,.16f);
    public Vector4 orbReflection = new(.55f,.385f,-2,.8f);
    private readonly Vector4[] positions = new Vector4[24];
    private readonly Vector4[] colors = new Vector4[24];
    private readonly Vector4[] aims = new Vector4[24];
    private readonly Vector4[] shapes = new Vector4[24];
    private readonly Vector4[] rights = new Vector4[24];
    private readonly Vector4[] ups = new Vector4[24];

    public void Apply()
    {
        int i = 0;
        foreach (var s in fixtures ?? System.Array.Empty<Source>())
        {
            if (s.fixture == null || !s.fixture.enabled || i>=24) continue;
            var t = s.fixture.transform;
            var p = t.position;
            var f = t.forward;
            var c = s.fixture.color * (s.fixture.intensity*s.radiantScale);
            positions[i] = new(p.x,p.y,p.z,s.type);
            colors[i] = new(c.r,c.g,c.b,1);
            aims[i] = new(f.x,f.y,f.z,s.cone);
            shapes[i] = new(s.size.x,s.size.y,s.rectangle?1:0,0);
            rights[i] = t.right;
            ups[i] = t.up;
            i++;
        }
        Shader.SetGlobalInt("_RoomLightCount",i);
        Shader.SetGlobalVectorArray("_RoomLightPos",positions);
        Shader.SetGlobalVectorArray("_RoomLightColor",colors);
        Shader.SetGlobalVectorArray("_RoomLightAim",aims);
        Shader.SetGlobalVectorArray("_RoomLightShape",shapes);
        Shader.SetGlobalVectorArray("_RoomLightRight",rights);
        Shader.SetGlobalVectorArray("_RoomLightUp",ups);
        Shader.SetGlobalVector("_RoomTuning",tuning);
        Shader.SetGlobalVector("_RoomOrb",orbReflection);
    }

    private void OnEnable() => Apply();
    private void LateUpdate() => Apply();
    private void OnValidate() => Apply();
}
