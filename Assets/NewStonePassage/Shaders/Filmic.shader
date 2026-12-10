Shader "Passage/Filmic" {
 Properties { _MainTex ("Image", 2D) = "black" {} }
 SubShader {
 Cull Off ZWrite Off ZTest Always
 Pass {
  CGPROGRAM
  #pragma vertex vert_img
  #pragma fragment frag
  #include "UnityCG.cginc"
  sampler2D _MainTex;
  float _Exposure, _Halo;
  float4 _MainTex_TexelSize;
  UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
  float3 _RayRight, _RayUp, _RayForward, _FogMin, _FogMax, _FogColor;
  float2 _LensShift;
  float _FogDensity;
  float3 rearFog(float2 uv, float3 c) {
   float eye=LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture,uv));
   float2 screen=2*(uv-.5-_LensShift);
   float3 ray=_RayForward+_RayRight*screen.x+_RayUp*screen.y;
   float3 inv=1/(ray+1e-7);
   float3 a=(_FogMin-_WorldSpaceCameraPos)*inv;
   float3 b=(_FogMax-_WorldSpaceCameraPos)*inv;
   float3 lo=min(a,b), hi=max(a,b);
   float start=max(0,max(lo.x,max(lo.y,lo.z)));
   float end=min(eye,min(hi.x,min(hi.y,hi.z)));
   return lerp(c,_FogColor,1-exp(-max(0,end-start)*_FogDensity*length(ray)));
  }
  float3 agx(float3 x) {
   const float3x3 inputMat=float3x3(
    .8424790623,.0784336,.0792237,
    .04232824,.8784686,.0791661,
    .04237565,.0784336,.87914297);
   const float3x3 outputMat=float3x3(
    1.196879,-0.0980209, -0.0990297,
    -.0528969,1.151903,-.0989612,
    -.0529716,-.0980435,1.1510737);
   x=mul(inputMat,x);
   x=saturate((log2(max(x,1e-8))+12.47393)/16.5);
   float3 x2=x*x, x4=x2*x2;
   x=15.5*x4*x2-40.14*x4*x+31.96*x4-6.868*x2*x+.4298*x2+.1191*x-.00232;
   x=pow(max(0,mul(outputMat,x)),2.2);
   return saturate(x);
  }
  float4 frag(v2f_img i):SV_Target {
   float2 d=_MainTex_TexelSize.xy*4.5;
   float3 c=tex2D(_MainTex,i.uv).rgb, glow=0;
   for (int k=0;k<8;k++) {
    float a=6.2831853*k/8;
    glow+=max(0,tex2D(_MainTex,i.uv+float2(cos(a),sin(a))*d).rgb-1.15);
   }
   return float4(agx(rearFog(i.uv,c+glow*_Halo/8)*exp2(_Exposure)),1);
  }
  ENDCG
 }
 }
}

