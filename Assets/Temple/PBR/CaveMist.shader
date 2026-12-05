Shader "Bronze Gate/Cave Mist"
{
    Properties
    {
        _Tint ("Scattering", Color) = (.56,.67,.76,1)
        _Density ("Density", Range(0,.5)) = .13
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-10" "RenderType"="Transparent" }
        Pass
        {
            Cull Front
            ZWrite Off
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _Tint;
            float _Density;
            CBUFFER_END
            struct Input { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings Vert(Input input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 eye = GetCameraPositionWS();
                float3 ray = normalize(i.positionWS - eye);
                float3 p = TransformWorldToObject(eye) * 2.0;
                float3 d = mul((float3x3)GetWorldToObjectMatrix(), ray) * 2.0;
                float a = dot(d,d);
                float b = dot(p,d);
                float disc = b*b - a*(dot(p,p)-1.0);
                if (disc <= 0.0) discard;
                float root = sqrt(disc);
                float start = max(0.0, (-b-root)/a);
                float end = (-b+root)/a;
                float raw = SampleSceneDepth(GetNormalizedScreenSpaceUV(i.positionCS));
                float opaque = LinearEyeDepth(raw, _ZBufferParams) / max(.01, -TransformWorldToViewDir(ray).z);
                end = min(end, opaque);
                float integral = 0;
                [unroll] for (int k = 0; k < 4; k++)
                {
                    float t = lerp(start,end,(k+.5)*.25);
                    float3 q = p + d*t;
                    float shape = saturate(1.0-dot(q,q));
                    integral += shape*shape;
                }
                float opacity = 1.0-exp(-_Density*max(0.0,end-start)*integral*.25);
                return half4(_Tint.rgb,opacity);
            }
            ENDHLSL
        }
    }
}
