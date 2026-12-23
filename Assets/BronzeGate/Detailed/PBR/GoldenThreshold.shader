Shader "Bronze Gate/Golden Threshold"
{
    Properties
    {
        _Opening ("Door Opening", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float _Opening;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 aperture : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.aperture = input.positionOS.xy;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 offset = (input.aperture - float2(0, .12)) * float2(2.2, 1.8);
                float core = exp(-3.2 * dot(offset, offset));
                float3 amber = float3(1.16, .53, .16);
                float3 whiteGold = float3(2.2, 1.67, .89);
                float spread = exp(-.88 * dot(offset, offset));
                float angle = atan2(offset.x, .5 + abs(offset.y));
                float ray = pow(.5 + .5 * cos(angle * 16.0 + .75 * offset.y), 5.0);
                float3 light = lerp(amber, whiteGold, saturate(.79 * core + .15 * spread));
                light += ray * spread * float3(.10, .085, .04);
                return half4(light * lerp(.16, .32, saturate(_Opening)), 1);
            }
            ENDHLSL
        }
    }
}
