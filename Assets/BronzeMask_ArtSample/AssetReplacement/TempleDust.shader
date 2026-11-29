Shader "BronzeMask/Light-Caught Temple Dust"
{
    Properties
    {
        _DustTint ("Dust in the key light", Color) = (0.91, 0.85, 0.70, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+8" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _DustTint;
            CBUFFER_END

            struct Input
            {
                float4 positionOS : POSITION;
                float2 corner : TEXCOORD0;
                float2 sizeAndPhase : TEXCOORD1;
                float4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Output
            {
                float4 positionCS : SV_POSITION;
                float2 corner : TEXCOORD0;
                half opacity : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Output Vert(Input input)
            {
                Output output = (Output)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float time = _Time.y * 0.33 + input.sizeAndPhase.y;
                float3 drift = float3(sin(time)*0.16,cos(time*0.73)*0.19,sin(time*0.88)*0.14);
                float3 center = TransformObjectToWorld(input.positionOS.xyz) + drift;
                float size = input.sizeAndPhase.x;
                float3 cameraPlane = mul((float3x3)UNITY_MATRIX_I_V,
                                        float3(input.corner.xy * float2(size,size * 0.73),0));
                output.positionCS = TransformWorldToHClip(center + cameraPlane);
                output.corner = input.corner;
                output.opacity = input.color.a * smoothstep(1.25, 3.0, distance(center, GetCameraPositionWS()))
                    * (0.88 + 0.12 * sin(time * 1.65));
                return output;
            }

            half4 Frag(Output input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half glow = 1 - smoothstep(0.04, 1, dot(input.corner,input.corner));
                half alpha = glow * input.opacity;
                return half4(_DustTint.rgb * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
