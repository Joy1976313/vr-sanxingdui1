Shader "Sanxingdui/Ritual Light"
{
    Properties { [HDR] _Radiance ("Linear radiance", Color) = (1,0.5,0.1,1) }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Radiance;
            float4 vert(float4 p:POSITION):SV_POSITION { return UnityObjectToClipPos(p); }
            float4 frag():SV_Target { return _Radiance; }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}

