Shader "Ring Cave/Skylight Scattering"
{
 Properties
 {
    _Aperture ("Broken skylight", 2D) = "gray" {}
    _Strength ("Air scattering", Range(0,2)) = 0.85
    _Daylight ("Daylight", Color) = (1,.86,.63,1)
 }
 SubShader
 {
    Tags {"RenderPipeline"="UniversalPipeline" "Queue"="Transparent-20" "RenderType"="Transparent"}
    Pass
    {
        Blend One One
        ZWrite Off
        ZTest LEqual
        Cull Off
        ColorMask RGB
        HLSLPROGRAM
        #pragma vertex vert
        #pragma fragment frag
        #pragma multi_compile_instancing
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct Varyings {float4 pos:SV_POSITION; float3 local:TEXCOORD0; float3 axis:TEXCOORD1; float cap:TEXCOORD2; float3 world:TEXCOORD3; UNITY_VERTEX_OUTPUT_STEREO};
        TEXTURE2D(_Aperture); SAMPLER(sampler_Aperture);
        CBUFFER_START(UnityPerMaterial)
        half4 _Daylight;
        float _Strength;
        CBUFFER_END
        Varyings vert(Attributes i)
        {
            Varyings o;
            UNITY_SETUP_INSTANCE_ID(i);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            o.pos=TransformObjectToHClip(i.positionOS.xyz);
            o.world=TransformObjectToWorld(i.positionOS.xyz);
            o.local=i.positionOS.xyz;
            o.axis=i.normalOS;
            o.cap=i.uv.x;
            return o;
        }
        half4 frag(Varyings i):SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            float h=saturate(i.local.y/89);
            float2 center = lerp(float2(5,-4),float2(-2,2.7),h);
            float2 halfExtent = lerp(float2(25,11),float2(9,4),h);
            float2 p = (i.local.xz-center)/halfExtent;
            float edge = max(abs(p.x),abs(p.y));
            float grain = SAMPLE_TEXTURE2D(_Aperture,sampler_Aperture,p*.26+.5).r;
            clip(.5-i.cap);
            clip(1.32-edge);
            float softness = lerp(.48,.23,h);
            float2 fade = 1-smoothstep(1-softness,1.24,abs(p)+.08*(grain-.4));
            float density = fade.x*fade.y*(.68+.55*grain)*lerp(.52,1.22,h)*smoothstep(0,.12,h);
            float3 view=GetWorldSpaceNormalizeViewDir(i.world);
            // Projected slice frequency increases with the absolute view cosine.
            // Cosine weighting integrates to a view-independent sum over the three stacks.
            float cosine=abs(dot(view,i.axis));
            float spacing=lerp(1.8,3,abs(i.axis.y));
            float scattering=density*cosine*spacing*.009*_Strength;
            return half4(_Daylight.rgb*scattering,0);
        }
        ENDHLSL
    }
 }
}

