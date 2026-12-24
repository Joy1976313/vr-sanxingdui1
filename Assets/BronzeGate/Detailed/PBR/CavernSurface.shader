Shader "Sanxingdui/Prologue/Cavern Surface"
{
 Properties
 {
  [MainTexture] _BaseMap("Albedo",2D)="white"{}
  [MainColor] _BaseColor("Tint",Color)=(1,1,1,1)
  [Normal] _BumpMap("Normal",2D)="bump"{}
  _BumpScale("Relief",Range(0,2))=1
  _Smoothness("Wet sheen",Range(0,1))=.4
  _Metallic("Metal",Range(0,1))=0
  [HideInInspector] _Cull("Cull",Float)=2
  [HideInInspector] _Cutoff("Cutoff",Float)=.5
 }
 SubShader
 {
  Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry"}
  Pass
  {
   Tags {"LightMode"="UniversalForwardOnly"}
   HLSLPROGRAM
   #pragma target 3.5
   #pragma vertex LitPassVertex
   #pragma fragment CaveFragment
   #pragma multi_compile_instancing
   #pragma multi_compile_fog
   #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
   #pragma multi_compile_fragment _ _SHADOWS_SOFT
   #define _NORMALMAP 1
   #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
   #include "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl"

   // Warm light pools around the four existing stair lamps in Prologue_Cave.
   half poolLight(float3 delta, half3 n)
   {
       float d = dot(delta,delta);
       return saturate(.22 + dot(n,delta)*rsqrt(.015+d))*saturate(1-d*.24)/(.27+d);
   }
   half4 CaveFragment(Varyings input):SV_Target
   {
       UNITY_SETUP_INSTANCE_ID(input);
       UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
       SurfaceData surf;
       InitializeStandardLitSurfaceData(input.uv,surf);
       InputData data;
       InitializeInputData(input,surf.normalTS,data);
       InitializeBakedGIData(input,data);
       float3 p=data.positionWS;
       half3 n=data.normalWS, v=data.viewDirectionWS;
       half detail=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,input.uv*3.71).g;
       half mineral=saturate(detail*3.2);
       surf.albedo*=.67+.61*mineral;
       surf.smoothness=clamp(surf.smoothness+.24*(mineral-.53),.18,.57);
       half3 c=UniversalFragmentPBR(data,surf).rgb;
       c/=1+.93*c;
       c*=lerp(.76,1.0,surf.metallic);
       // Cool reflected skylight, strongest on grazing rock facets.
       half edge=1-saturate(dot(n,v));
       half skylight=saturate(.45+dot(n,half3(.46,.74,.31))*.6);
       float z=p.z-6;
       c+=half3(.58,.8,1)*skylight*(surf.albedo*.42+edge*edge*.033)*(.32+.68*mineral)/(1+.026*z*z);
       half fire=poolLight(float3(-1.45,-.5,4)-p,n)+poolLight(float3(1.52,-1.45,8.7)-p,n)
                +poolLight(float3(1.90,-2.85,15.6)-p,n)+poolLight(float3(-1.9,-2.85,15.6)-p,n);
       // Reflect the vertical aperture along the wet approach.
       float gate=saturate((p.z-9)*.145)*saturate((3.5-p.y)*.46);
       half bronze=surf.metallic*saturate(.68-p.x*.20)*saturate(.8+p.y*.2);
       c+=bronze*half3(.034,.058,.071)*(.3+mineral)*skylight;
       float x=abs(p.x+.12*n.x);
       half rim=gate/(1+13*x*x);
       half streak=gate*saturate(n.y)*saturate(dot(reflect(-v,n),normalize(float3(-p.x,.9,18.1-p.z))))/(1+2*x*x);
       half3 gold=half3(1,.51,.16);
       c+=gold*(surf.albedo+.032)*(fire*2.1+rim*1.12);
       c+=gold*streak*streak*(.05+.25*mineral);
       return half4(MixFog(c,data.fogCoord),1);
   }
   ENDHLSL
  }
  UsePass "Universal Render Pipeline/Lit/ShadowCaster"
  UsePass "Universal Render Pipeline/Lit/DepthOnly"
  UsePass "Universal Render Pipeline/Lit/DepthNormals"
 }
}
