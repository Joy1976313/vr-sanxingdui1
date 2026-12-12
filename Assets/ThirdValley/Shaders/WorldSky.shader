Shader "Sanxingdui/Panoramic Sky"
{
    Properties
    {
        _Sky ("Blender equirectangular HDR sky", 2D) = "grey" {}
        _Exposure ("Sky intensity", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off Fog { Mode Off }
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _Sky;
            float _Exposure;
            struct skyv { float4 position:SV_POSITION; float3 direction:TEXCOORD0; };
            skyv vert(appdata_base a) {
                skyv o;
                o.position=UnityObjectToClipPos(a.vertex);
                o.direction=a.vertex.xyz;
                return o;
            }
            float4 frag(skyv i):SV_Target {
                float3 d=normalize(i.direction);
                float2 uv=float2(.5+atan2(d.x,d.z)*.159154943,.5+asin(clamp(d.y,-1,1))*.318309886);
                return float4(tex2D(_Sky,uv).rgb*_Exposure,1);
            }
            ENDCG
        }
    }
    Fallback Off
}

