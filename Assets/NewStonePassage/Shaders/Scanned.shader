Shader "Passage/Scanned PBR" {
 Properties {
  _MainTex ("Base color", 2D) = "white" {}
  _RoughTex ("Roughness", 2D) = "white" {}
  _NormalTex ("Tangent normal", 2D) = "bump" {}
  _HeightTex ("Height", 2D) = "gray" {}
  _Tint ("Linear tint", Vector) = (1,1,1,1)
  _Roughness ("Roughness range", Vector) = (0.5,0.8,0,0)
  _Metal ("Metalness", Range(0,1)) = 0
  _NormalStrength ("Normal strength", Range(0,2)) = 1
  _HeightStrength ("Height strength", Range(0,2)) = 0.2
  _Bounce ("Localized indirect fill", Range(0,1)) = 0
  _Mottle ("Weathering", Range(0,1)) = 0
 }
 SubShader {
  Tags { "RenderType"="Opaque" } LOD 300
  Cull Off
  CGPROGRAM
  #pragma surface surf Standard fullforwardshadows addshadow
  #pragma target 3.0
  #include "UnityStandardUtils.cginc"
  sampler2D _MainTex, _RoughTex, _NormalTex, _HeightTex;
  float4 _Tint, _Roughness;
  half _Metal, _NormalStrength, _HeightStrength, _Mottle, _Bounce;
  struct Input { float2 uv_MainTex; float3 worldPos; };
  float hash31(float3 p) { return frac(sin(dot(p,float3(127.1,311.7,74.7)))*43758.5453); }
  float valueNoise(float3 p) {
   float3 i=floor(p), f=frac(p); f=f*f*(3-2*f);
   return lerp(lerp(lerp(hash31(i),hash31(i+float3(1,0,0)),f.x),lerp(hash31(i+float3(0,1,0)),hash31(i+float3(1,1,0)),f.x),f.y),
   lerp(lerp(hash31(i+float3(0,0,1)),hash31(i+float3(1,0,1)),f.x),lerp(hash31(i+float3(0,1,1)),hash31(i+1),f.x),f.y),f.z);
  }
  void surf(Input i, inout SurfaceOutputStandard o) {
   float2 u=i.uv_MainTex;
   float3 q=i.worldPos*float3(2.0,1.04,1.42);
   half m=saturate(valueNoise(q)*.67+valueNoise(q*3.53)*.33);
   o.Albedo=tex2D(_MainTex,u).rgb*_Tint.rgb*lerp(1,lerp(.35,1.18,m),_Mottle);
   float nearWall=exp(-pow((i.worldPos.z-3.85)*.38,2)-pow((i.worldPos.y-1.99)*.68,2));
   o.Emission=o.Albedo*half3(1.0,.79,.58)*_Bounce*nearWall;
   o.Metallic=_Metal;
   o.Smoothness=1-lerp(_Roughness.x,_Roughness.y,tex2D(_RoughTex,u).r);
   half3 normal=UnpackScaleNormal(tex2D(_NormalTex,u),_NormalStrength);
   half h=tex2D(_HeightTex,u).r;
   float stepSize=.0013;
   normal.xy+=half2(h-tex2D(_HeightTex,u+float2(stepSize,0)).r,h-tex2D(_HeightTex,u+float2(0,stepSize)).r)*_HeightStrength;
   o.Normal=normalize(normal);
   o.Alpha=1;
  }
  ENDCG
 }
 FallBack "Diffuse"
}
