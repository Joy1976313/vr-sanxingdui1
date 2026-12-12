Shader "Corridor/PBR with Baked Transport"
{
 Properties
 {
    _Color ("PBR tint", Color) = (1,1,1,1)
    _MainTex ("Base color (sRGB)", 2D) = "white" {}
    _BumpMap ("Tangent normal", 2D) = "bump" {}
    _RoughMap ("Roughness (linear)", 2D) = "white" {}
    _MetalMap ("Metallic (linear)", 2D) = "white" {}
    _HeightMap ("Surface height (linear)", 2D) = "black" {}
    _NormalWeight ("Normal strength", Range(0,1)) = 0.65
    _Rough ("Roughness offset", Range(0,1)) = 0.1
    _RoughGain ("Roughness map weight", Range(0,1)) = 0.7
    _Metal ("Metallic scale", Range(0,1)) = 0.0
    _LightBake ("Cycles surface light transport (UV1)", 2D) = "black" {}
    _BakeMix ("Baked preview / realtime PBR blend", Range(0,1)) = 1
    _BakeGain ("Baked luminance", Float) = 1
    _BakeTint ("Baked linear color multiplier", Vector) = (1,1,1,1)
    _EmissionGain ("Realtime emission", Float) = 0
    _FloorGloss ("Camera-dependent floor sheen", Range(0,1)) = 0
 }
 SubShader
 {
    Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="Opaque"}
    Cull Off
    Pass
    {
       Tags {"LightMode"="UniversalForwardOnly"}
       HLSLPROGRAM
       #pragma target 3.5
       #pragma vertex Vert
       #pragma fragment Frag
       #pragma multi_compile_instancing
       #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
       #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

       TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
       TEXTURE2D(_LightBake); SAMPLER(sampler_LightBake);
       CBUFFER_START(UnityPerMaterial)
           float4 _MainTex_ST, _LightBake_ST, _Color, _BakeTint;
           float _BakeMix, _BakeGain, _EmissionGain;
       CBUFFER_END

       struct Attributes
       {
           float4 positionOS : POSITION;
           float3 normalOS : NORMAL;
           float2 uv : TEXCOORD0;
           float2 bakedUV : TEXCOORD1;
           UNITY_VERTEX_INPUT_INSTANCE_ID
       };

       struct Varyings
       {
           float4 positionCS : SV_POSITION;
           float3 normalWS : TEXCOORD0;
           float2 uv : TEXCOORD1;
           float2 bakedUV : TEXCOORD2;
           UNITY_VERTEX_OUTPUT_STEREO
       };

       Varyings Vert(Attributes input)
       {
           Varyings output;
           UNITY_SETUP_INSTANCE_ID(input);
           UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
           output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
           output.normalWS = TransformObjectToWorldNormal(input.normalOS);
           output.uv = TRANSFORM_TEX(input.uv, _MainTex);
           output.bakedUV = TRANSFORM_TEX(input.bakedUV, _LightBake);
           return output;
       }

       half4 Frag(Varyings input, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
       {
           UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
           half3 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).rgb;
           half3 smoothTex = SAMPLE_TEXTURE2D_BIAS(_MainTex, sampler_MainTex, input.uv, 2.3).rgb;
           half3 baked = max(SAMPLE_TEXTURE2D(_LightBake, sampler_LightBake, input.bakedUV).rgb, 0);
           baked *= lerp(1, clamp((tex + 0.018) / (smoothTex + 0.018), 0.69, 1.39), 0.52);
           half3 normal = normalize(input.normalWS) * IS_FRONT_VFACE(face, 1.0, -1.0);
           Light sun = GetMainLight();
           half3 diffuse = SampleSH(normal) + sun.color * saturate(dot(normal, sun.direction));
           half3 realtime = tex * _Color.rgb * (diffuse + _EmissionGain);
           return half4(lerp(realtime, baked * _BakeGain * _BakeTint.rgb, _BakeMix), 1);
       }
       ENDHLSL
    }
 }
 SubShader
 {
    Tags {"RenderType"="Opaque"}
    Cull Off
    LOD 300
    CGPROGRAM
    #pragma target 3.5
    #pragma surface surf Standard fullforwardshadows addshadow
    #include "UnityCG.cginc"
    sampler2D _MainTex, _BumpMap, _RoughMap, _MetalMap, _LightBake;
    float4 _Color, _BakeTint, _CorridorSpecLights[16], _CorridorSpecColors[16];
    float _NormalWeight,_Rough,_RoughGain,_Metal,_BakeMix,_BakeGain,_EmissionGain,_FloorGloss;
    int _CorridorSpecCount;
    struct Input
    {
        float2 uv_MainTex;
        float2 uv2_LightBake;
        float3 worldPos;
        float3 worldNormal;
        INTERNAL_DATA
    };
    void surf(Input IN, inout SurfaceOutputStandard o)
    {
       float3 tex=tex2D(_MainTex, IN.uv_MainTex).rgb;
       float3 col=tex*_Color.rgb;
       float3 nm=UnpackNormal(tex2D(_BumpMap,IN.uv_MainTex));
       o.Normal=normalize(lerp(float3(0,0,1),nm,_NormalWeight));
       float rough=saturate(_Rough + _RoughGain*tex2D(_RoughMap,IN.uv_MainTex).r);
       o.Albedo=col*(1-_BakeMix);
       o.Metallic=_Metal*tex2D(_MetalMap,IN.uv_MainTex).r*(1-_BakeMix);
       o.Smoothness=(1-rough)*(1-_BakeMix);
       float3 baked=max(tex2D(_LightBake,IN.uv2_LightBake).rgb,0);
       float3 smoothTex=tex2Dbias(_MainTex,float4(IN.uv_MainTex,0,2.3)).rgb;
       baked*=lerp(1,clamp((tex+0.018)/(smoothTex+0.018),0.69,1.39),0.52);
       float3 glint=0;
       if(_FloorGloss>0.001 && _BakeMix>0.001)
       {
          float3 normal=normalize(lerp(float3(0,1,0),WorldNormalVector(IN,o.Normal),0.30));
          float3 view=normalize(_WorldSpaceCameraPos-IN.worldPos);
          float3 reflectDir=reflect(-view,normalize(lerp(float3(0,1,0),normal,0.13)));
          float nv=max(dot(normal,view),0.02);
          float width=lerp(0.13,0.34,rough);
          float a2=width*width;
          for(int j=0;j<_CorridorSpecCount;j++)
          {
             float3 delta=_CorridorSpecLights[j].xyz-IN.worldPos;
             float d2=dot(delta,delta);
             float3 light=delta*rsqrt(max(0.01,d2));
             float3 h=normalize(view+light);
             float nh=max(dot(normal,h),0);
             float nl=max(dot(normal,light),0);
             float denom=nh*nh*(a2-1)+1;
             float distribution=a2/(3.14159*denom*denom);
             float fresnel=0.034+0.25*pow(1-saturate(dot(view,h)),5);
             float reach=delta.y/max(0.05,reflectDir.y);
             float2 surfaceDelta=reflectDir.xz*reach-delta.xz;
             float2 softArea=surfaceDelta/float2(.58,1.21);
             float sheen=exp(-dot(softArea,softArea));
             glint += _CorridorSpecColors[j].rgb*(_CorridorSpecLights[j].w*.175*sheen)*
                 lerp(.23,1.46,saturate(rough*1.62))*lerp(.82,1.18,saturate(nm.y*.8+.5));
             glint += _CorridorSpecColors[j].rgb * (_CorridorSpecLights[j].w/(d2+0.13)) *
                (fresnel*distribution*(nl/(0.30+4*nl*nv)));
          }
       }
       o.Emission=_BakeMix*(baked*_BakeGain*_BakeTint.rgb+glint*_FloorGloss)+col*_EmissionGain*(1-_BakeMix);
       o.Alpha=1;
    }
    ENDCG
 }
 FallBack "Diffuse"
}



