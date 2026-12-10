Shader "BronzeMask/Local Temple Mist"
{
    Properties
    {
        _MistTint ("Scattered Light", Color) = (0.44, 0.49, 0.53, 1)
        _Density ("Density Per Meter", Range(0, 0.3)) = 0.05
        _Cone ("Shaft Shape", Range(0, 1)) = 0
        _Breakup ("Irregular cloud density", Range(0, 1)) = 0
        _DriftSeed ("Cloud phase", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+6" "RenderType"="Transparent" }
        Pass
        {
            Name "Local mist"
            Tags { "LightMode"="UniversalForward" }
            Cull Front
            ZWrite Off
            ZTest Always
            Blend One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _MistTint;
                float _Density;
                float _Cone;
                float _Breakup;
                float _DriftSeed;
            CBUFFER_END

            struct Input
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Output
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Output Vert(Input input)
            {
                Output output = (Output)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                return output;
            }

            float Shape(float3 p)
            {
                float softCloud = 1 - smoothstep(0.05, 1.0, dot(p, p) * 4.0);
                float radius = lerp(0.46, 0.09, saturate(p.y + 0.5));
                float edge = 1 - smoothstep(0.07, 1.0, dot(p.xz, p.xz) / (radius * radius));
                float ends = smoothstep(-0.50, -0.24, p.y) * (1 - smoothstep(0.27, 0.50, p.y));
                return lerp(softCloud, edge * ends, _Cone);
            }

            float BrokenDensity(float3 p, float ripple)
            {
                float phase = _DriftSeed + _Time.y * 0.065;
                float value = 0.54
                    + 0.23 * sin(dot(p, float3(19.1, 8.2, 11.5)) + phase)
                    + 0.14 * sin(dot(p, float3(-12.8, 24.7, 7.4)) - phase * 0.71)
                    + 0.09 * ripple;
                return lerp(0.10, 1.05, smoothstep(0.39, 0.77, value));
            }

            half4 Frag(Output input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float3 eye = GetCameraPositionWS();
                float3 direction = normalize(input.positionWS - eye);
                float4x4 inverseModel = GetWorldToObjectMatrix();
                float3 origin = mul(inverseModel, float4(eye, 1)).xyz;
                float3 ray = mul((float3x3)inverseModel, direction);
                float3 safeRay = lerp(-1.0, 1.0, step(0.0, ray)) * max(abs(ray), 1e-6);
                float3 a = (-0.5 - origin) / safeRay;
                float3 b = ( 0.5 - origin) / safeRay;
                float3 first = min(a, b);
                float3 last = max(a, b);
                float near = max(0.025, max(first.x, max(first.y, first.z)));
                float far = min(last.x, min(last.y, last.z));

                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float deviceDepth = SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                    deviceDepth = lerp(UNITY_NEAR_CLIP_VALUE, 1, deviceDepth);
                #endif
                float3 scenePosition = ComputeWorldSpacePosition(uv, deviceDepth, UNITY_MATRIX_I_VP);
                far = min(far, dot(scenePosition - eye, direction) - 0.012);
                if (far <= near)
                    return half4(0, 0, 0, 0);

                const int steps = 8;
                float dt = (far - near) / steps;
                float accumulation = 0;
                [unroll] for (int i = 0; i < steps; ++i)
                {
                    float3 q = origin + ray * (near + (i + 0.5) * dt);
                    float ripple = sin(q.x * 18.0 + q.z * 13.0 + cos(q.y * 17.0) + _Time.y * 0.17);
                    float micro = 0.91 + 0.09 * ripple;
                    if (_Breakup > 0)
                        micro = lerp(micro, BrokenDensity(q,ripple), _Breakup);
                    accumulation += Shape(q) * micro;
                }
                float alpha = min(0.43, 1 - exp(-_Density * dt * accumulation));
                return half4(_MistTint.rgb * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
