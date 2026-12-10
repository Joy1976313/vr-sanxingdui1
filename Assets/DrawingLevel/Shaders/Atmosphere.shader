Shader "Hidden/Corridor/Atmosphere and AgX"
{
 Properties { _MainTex ("Scene buffer",2D)="black" {} _Lut("AgX display transform",2D)="gray" {} }
 SubShader
 {
  Cull Off ZWrite Off ZTest Always
  CGINCLUDE
  #include "UnityCG.cginc"
  sampler2D _MainTex, _Lut, _GlowTex;
  UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
  float4 _MainTex_TexelSize, _BlurStep, _CameraOrigin, _CameraForward, _CameraUp, _CameraRight;
  float4 _ScatterLights[16], _ScatterColors[16];
  float _Density, _BloomStrength, _ExposureStops, _ScatterStrength;
  int _ScatterCount;
  float3 hdrGloss(float3 c)
  {
    float peak=max(c.r,max(c.g,c.b));
    return c*saturate((peak-0.85)/max(peak,0.001));
  }
  fixed4 bright(v2f_img i):SV_Target
  {
    return float4(hdrGloss(tex2D(_MainTex,i.uv).rgb),1);
  }
  float4 blur(v2f_img i):SV_Target
  {
    float2 d=_BlurStep.xy;
    float3 v=tex2D(_MainTex,i.uv).rgb*0.228;
    v+=(tex2D(_MainTex,i.uv+d).rgb+tex2D(_MainTex,i.uv-d).rgb)*0.190;
    v+=(tex2D(_MainTex,i.uv+2*d).rgb+tex2D(_MainTex,i.uv-2*d).rgb)*0.122;
    v+=(tex2D(_MainTex,i.uv+3*d).rgb+tex2D(_MainTex,i.uv-3*d).rgb)*0.054;
    v+=(tex2D(_MainTex,i.uv+4*d).rgb+tex2D(_MainTex,i.uv-4*d).rgb)*0.020;
    return float4(v,1);
  }
  float3 agx(float3 rgb)
  {
    const float n=48;
    float3 p=saturate((log2(max(rgb,0)+0.000244140625)+12)/18)*(n-1);
    float q=floor(p.b);
    float2 uv=float2((p.r+q*n+0.5)/(n*n),(p.g+0.5)/n);
    float2 uv1=uv+float2((q<n-1)?1/n:0,0);
    return lerp(tex2D(_Lut,uv).rgb,tex2D(_Lut,uv1).rgb,frac(p.b));
  }
  float4 composite(v2f_img i):SV_Target
  {
    float3 raw=tex2D(_MainTex,i.uv).rgb;
    float2 dp=i.uv;
    #if UNITY_UV_STARTS_AT_TOP
    if (_MainTex_TexelSize.y < 0) dp.y=1-dp.y;
    #endif
    float rayDepth=LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture,dp));
    float2 p=dp*2-1;
    float3 ray=_CameraForward.xyz+p.x*_CameraRight.xyz+p.y*_CameraUp.xyz;
    float len=min(length(ray)*rayDepth,24);
    float3 dir=normalize(ray);
    float3 sum=0;
    float trans=1;
    const int steps=24;
    float stride=len/steps;
    float jitter=frac(52.9829189*frac(dot(i.uv*_ScreenParams.xy,float2(.06711056,.00583715))));
    for(int j=0;j<steps;j++)
    {
        float3 q=_CameraOrigin.xyz+dir*stride*(j+jitter);
        if(abs(q.x)>2.7 || q.y<0 || q.y>5.9 || q.z<-6.85 || q.z>10.74) continue;
        float density=_Density*lerp(0.38,1.5,saturate((q.z+5.8)/16.5));
        float3 fogLight=float3(0.039,0.018,0.006);
        for(int k=0;k<_ScatterCount;k++)
        {
            float3 delta=_ScatterLights[k].xyz-q;
            float d2=dot(delta,delta);
            fogLight+=_ScatterColors[k].rgb*(_ScatterLights[k].w/max(d2+0.14,0.14));
        }
        float absorp=1-exp(-density*stride);
        sum+=fogLight*(trans*absorp);
        trans*=1-absorp;
    }
    float3 rgb=max(0,raw*trans+sum*_ScatterStrength+tex2D(_GlowTex,i.uv).rgb*_BloomStrength);
    return float4(agx(rgb*exp2(_ExposureStops)),1);
  }
  ENDCG
  Pass { CGPROGRAM
   #pragma target 3.5
   #pragma vertex vert_img
   #pragma fragment bright
   ENDCG
  }
  Pass { CGPROGRAM
   #pragma target 3.5
   #pragma vertex vert_img
   #pragma fragment blur
   ENDCG
  }
  Pass { CGPROGRAM
   #pragma target 3.5
   #pragma vertex vert_img
   #pragma fragment composite
   ENDCG
  }
 }
}

