Shader "Sanxingdui/Temple/Sacred Tree"
{
 Properties
 {
  [MainTexture] _BaseMap("Albedo",2D)="white"{}
  [MainColor] _BaseColor("Tint",Color)=(1,1,1,1)
  _Pitting("Casting grain",2D)="gray"{}
  [Normal] _BumpMap("Normal",2D)="bump"{}
  _BumpScale("Relief",Range(0,2))=1
  _Smoothness("Burnish",Range(0,1))=.4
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
   #pragma fragment TreeFragment
   #pragma multi_compile_instancing
   #pragma multi_compile_fog
   #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
   #pragma multi_compile_fragment _ _SHADOWS_SOFT
   #define _NORMALMAP 1
   #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
   #include "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl"

   TEXTURE2D(_Pitting); SAMPLER(sampler_Pitting);
   // Stepped rings around the cast trunk sleeves.
   float bands(float3 p)
   {
       float u=atan2(p.z,p.x)*1.9098593;
       float2 uv=float2(u,p.y*1.65);
       float2 q=abs(frac(uv)-.5);
       float groove=abs(max(q.x,q.y*2.65)-.33);
       float aa=max(fwidth(u),fwidth(uv.y)*2.65);
       float motif=1-smoothstep(.03,.03+aa,groove);
       float rails=1-smoothstep(.014,.014+aa,abs(q.y-.19));
       return (motif+rails)*saturate(1-aa*3)*smoothstep(1.5,2,p.y)*(1-smoothstep(.34,.57,length(p.xz)));
   }
   half4 TreeFragment(Varyings input):SV_Target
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
       float2 plane=float2(p.x+.61*p.z,p.y-.48*p.z);
       half pits=SAMPLE_TEXTURE2D(_Pitting,sampler_Pitting,plane*.69).g;
       half mottling=SAMPLE_TEXTURE2D(_Pitting,sampler_Pitting,plane.yx*.22).r;
       half grain=saturate((pits-.305)*3.55+(mottling-.34)*1.72+.46);
       half3 oxide=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,input.uv*4.73+.29).rgb;
       half noise=saturate(dot(oxide,half3(3,4,2)));
       half3 grainSlope=ddx(pits)*normalize(ddx(p)+float3(1e-6,0,0))+ddy(pits)*normalize(ddy(p)+float3(0,1e-6,0));
       n=normalize(n-.76*(grainSlope-n*dot(n,grainSlope)));
       data.normalWS=n;
       half patina=smoothstep(-.06,.065,.36*(surf.albedo.g-surf.albedo.r)+(noise-.38)*.086+(grain-.43)*.129);
       half trim=bands(p+float3(.01,0,.99));
       half3 alloy=lerp(half3(.102,.074,.047),half3(.062,.098,.066),patina);
       surf.albedo=lerp(alloy*(.19+.31*noise+1.12*grain),half3(.243,.174,.081),trim*.74);
       surf.metallic=lerp(.73,.36,patina);
       surf.smoothness=clamp(.39-.13*patina+.26*grain,.26,.68);
       half3 c=UniversalFragmentPBR(data,surf).rgb;
       half edge=1-saturate(dot(n,v));
       half key=saturate(dot(n,half3(-.465,.802,.375)));
       half side=saturate(dot(n,half3(.754,.422,-.5)));
       half3 sky=half3(.73,.88,1);
       half highlight=pow(saturate(dot(n,normalize(v+half3(-.465,.802,.375)))),36);
       c+=surf.albedo*(.085+key*.73+side*.27)*sky;
       c+=sky*(edge*edge*(.035+side*.19+key*.1)+highlight*.18)*(.18+grain*.85);
       c+=half3(1,.64,.29)*(.023*trim+pow(saturate(dot(n,half3(.18,-.92,.34))),6)*.038)*saturate(3-p.y);
       return half4(MixFog(c,data.fogCoord*.66),1);
   }
   ENDHLSL
  }
  UsePass "Universal Render Pipeline/Lit/ShadowCaster"
  UsePass "Universal Render Pipeline/Lit/DepthOnly"
  UsePass "Universal Render Pipeline/Lit/DepthNormals"
 }
}
