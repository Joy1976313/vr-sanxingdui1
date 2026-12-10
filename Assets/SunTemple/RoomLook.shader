Shader "Hidden/Chamber/Camera Look"
{
    Properties
    {
        _MainTex ("Scene",2D) = "white" {}
        _ViewLut ("AgX LUT",2D) = "white" {}
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"
            sampler2D _MainTex, _ViewLut;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            float4 _MainTex_TexelSize;
            float4 _Origin, _CameraRight, _CameraUp, _CameraForward;
            float4 _VolumeParameters;
            float _Exposure, _Bloom, _UseGeometryAlpha, _CameraFar;

            float band(float2 xy,float center,float y,float width,float depth,float descend)
            {
                float2 q=(xy-float2(-.49+center*(.76+.24*(1-descend)),y+1.08*descend))/float2(width,depth);
                return exp(-dot(q,q)*.56);
            }
            float2 density(float3 p)
            {
                float3 b=float3(-p.x,-p.z,p.y);
                if (b.z<.015 || b.z>15.05 || dot(b.xy-float2(-.49,0),b.xy-float2(-.49,0))>80)
                    return 0;
                float a=saturate(1-b.z/14.5);
                float h=saturate(b.z*.75)*saturate((14.8-b.z)*.63);
                float rays=0;
                if (abs(b.x+.49)<2.85 && abs(b.y-.6)<2.75)
                {
                    rays=band(b.xy,-1.21,.14,.097,.40,a)+band(b.xy,-.68,.31,.15,.49,a)
                        +band(b.xy,-.16,.08,.096,.58,a)+band(b.xy,.34,.23,.103,.46,a)
                        +band(b.xy,.79,.54,.133,.49,a)+band(b.xy,1.17,.29,.081,.37,a);
                    rays*=h*(.77+.17*sin(b.z*2.7+b.x*11)*cos(b.y*7.2)+.14*sin(b.y*13-b.z*.81));
                }
                float overhead=exp(-.025*dot(b.xy-float2(-1.3,-2.7),b.xy-float2(-1.3,-2.7)))*smoothstep(4.1,12.5,b.z);
                float floorGlow=exp(-b.z*3.8-.15*(b.y-1)*(b.y-1)-.06*(b.x+.49)*(b.x+.49));
                return float2(rays,overhead*.48+floorGlow*.30+.048);
            }
            float3 agx(float3 source)
            {
                float3 t=saturate(log2(1+max(0,source)*8.0)/log2(385.0))*32;
                float l=floor(t.b);
                float r=min(32,l+1);
                float2 uv0=float2((l*33+t.r+.5)/1089,(t.g+.5)/33);
                float2 uv1=float2((r*33+t.r+.5)/1089,(t.g+.5)/33);
                return lerp(tex2D(_ViewLut,uv0).rgb,tex2D(_ViewLut,uv1).rgb,frac(t.b));
            }
            float3 brights(float2 uv)
            {
                return min(max(0,tex2D(_MainTex,uv).rgb-1.1),5.0);
            }
            float shotDepth(float2 imageUV,float2 depthUV)
            {
                return _UseGeometryAlpha>.5
                    ? tex2D(_MainTex,imageUV).a*_CameraFar
                    : LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture,depthUV));
            }
            half4 frag(v2f_img i):SV_Target
            {
                float2 uv=i.uv;
                float2 depthUV=uv;
                #if UNITY_UV_STARTS_AT_TOP
                if (_MainTex_TexelSize.y<0) depthUV.y=1-depthUV.y;
                #endif
                float4 surface=tex2D(_MainTex,uv);
                float3 col=surface.rgb;
                float z=shotDepth(uv,depthUV);
                float2 resolution=abs(_MainTex_TexelSize.xy);
                float2 tx=float2(resolution.x,0);
                float2 ty=float2(0,resolution.y);
                float a=shotDepth(uv+tx,depthUV+tx);
                float b=shotDepth(uv-tx,depthUV-tx);
                float c=shotDepth(uv+ty,depthUV+ty);
                float d=shotDepth(uv-ty,depthUV-ty);
                float m2=min(min(max(a,b),max(c,d)),max(min(a,b),min(c,d)));
                z=lerp(z,m2,smoothstep(.34,1.15,z-m2)*.95);
                float2 ndc=depthUV*2-1;
                float3 increment=_CameraForward.xyz+_CameraRight.xyz*ndc.x*_CameraRight.w+_CameraUp.xyz*ndc.y*_CameraUp.w;
                const float stepLen=.245;
                float scale=length(increment);
                float end=min(z,35);
                float3 accum=0;
                float trans=1;
                [loop] for (int j=0;j<143;j++)
                {
                    float begin=j*stepLen;
                    if (begin>=end) break;
                    float span=min(end-begin,stepLen);
                    float stepWorld=span*scale;
                    float3 current=_Origin.xyz+increment*(begin+.50*span);
                    float2 f=density(current);
                    float e=f.x*_VolumeParameters.x;
                    float h=f.y*_VolumeParameters.y;
                    accum+= trans*stepWorld*(e*float3(1,.80,.43)+h*float3(.94,.80,.52));
                    trans*=exp(-stepWorld*(e*_VolumeParameters.z+h*_VolumeParameters.w));
                }
                float2 t=abs(_MainTex_TexelSize.xy);
                float3 fog=(brights(uv+t*float2(3,0))+brights(uv-t*float2(3,0))+
                    brights(uv+t*float2(0,3))+brights(uv-t*float2(0,3)))*.16;
                fog+=(brights(uv+t*float2(9,7))+brights(uv+t*float2(-9,7))+
                    brights(uv+t*float2(9,-7))+brights(uv-t*float2(9,7)))*.066;
                return float4(agx((col*trans+accum+fog*_Bloom)*exp2(_Exposure)),1);
            }
            ENDCG
        }
    }
}
