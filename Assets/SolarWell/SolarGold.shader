Shader "Sanxingdui/Solar Gold"
{
    Properties
    {
        [HDR] _BaseColor ("Gold color", Color) = (1, 0.65, 0.18, 1)
        _ShadeWeight ("Staff shading", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            Name "SolarGold"
            Tags { "LightMode" = "UniversalForwardOnly" }
            Cull Off
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _ShadeWeight;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half3 normal = normalize(input.normalWS);
                half3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                const half3 key = half3(0.36, 0.88, -0.31);
                half diffuse = 0.28h + 0.72h * saturate(dot(normal, key));
                half highlight = pow(saturate(dot(normal, SafeNormalize(key + view))), 32.0h);
                half3 gold = _BaseColor.rgb * diffuse + half3(0.38h, 0.24h, 0.11h) * highlight;
                return half4(lerp(_BaseColor.rgb, gold, _ShadeWeight), _BaseColor.a);
            }
            ENDHLSL
        }
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            Cull Off
            ZWrite On
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            half4 _BaseColor;
            half _ShadeWeight;

            struct Vertex
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Fragment
            {
                float4 position : SV_POSITION;
                float3 worldPosition : TEXCOORD0;
                half3 normal : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Fragment Vert(Vertex input)
            {
                Fragment output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_OUTPUT(Fragment, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.position = UnityObjectToClipPos(input.position);
                output.worldPosition = mul(unity_ObjectToWorld, input.position).xyz;
                output.normal = UnityObjectToWorldNormal(input.normal);
                return output;
            }

            half4 Frag(Fragment input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                const half3 key = half3(0.36, 0.88, -0.31);
                half3 view = normalize(UnityWorldSpaceViewDir(input.worldPosition));
                half3 normal = normalize(input.normal);
                half diffuse = 0.28h + 0.72h * saturate(dot(normal, key));
                half highlight = pow(saturate(dot(normal, normalize(key + view))), 32.0h);
                half3 gold = _BaseColor.rgb * diffuse + half3(0.38h, 0.24h, 0.11h) * highlight;
                return half4(lerp(_BaseColor.rgb, gold, _ShadeWeight), _BaseColor.a);
            }
            ENDCG
        }
    }
}
