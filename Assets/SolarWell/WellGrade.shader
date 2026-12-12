Shader "Hidden/Solar Well/Atmosphere and Grade"
{
    Properties { _MainTex("Color",2D)="white" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment shade
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            float4 _Grade, _Air, _Eye, _Direction, _R00, _R10, _R01, _R11, _ShotExposure;

            float3 agx(float3 val) {
                const float3x3 inset=float3x3(.842479,.0784336,.0792237,
                    .0423282,.8784686,.0791661,.0423757,.0784336,.8791429);
                const float3x3 outset=float3x3(1.196879,-.0980209,-.0990297,
                    -.0528969,1.151903,-.0989612,-.0529716,-.0980435,1.1510737);
                float3 x=saturate((log2(max(mul(inset,val),1e-6))+12.47393)/16.5);
                float3 x2=x*x, x4=x2*x2;
                x=15.5*x4*x2-40.14*x4*x+31.96*x4-6.868*x2*x+.4298*x2+.1191*x-.00232;
                x=pow(max(x,0),1.11);
                return max(mul(outset,pow(max(x,0),2.2)),0);
            }

            float3 shafts(float3 ray,float distance) {
                float3 solarAxis=normalize(float3(.13,-1,.24));
                float3 roomAxis=normalize(float3(1.3,-.3,-1.05));
                float3 light=0;
                [unroll] for (int j=0;j<14;j++) {
                    float3 samplePos=_Eye.xyz+ray*distance*(j+.5)/14;
                    float3 delta=samplePos-float3(-.71,8.05,-1.12);
                    float h=dot(delta,solarAxis);
                    float lateral=length(delta-h*solarAxis);
                    float r=1.28+.085*max(h,0);
                    float upper=exp(-1.72*pow(lateral/r,2))*exp(-max(h,0)*.16)
                        *smoothstep(-.5,1,h)*(1-smoothstep(6,12,h));
                    delta=samplePos-float3(1.58,2.31,-5.45);
                    h=dot(delta,roomAxis);
                    lateral=length(delta-h*roomAxis);
                    float local=exp(-3.15*pow(lateral/(.64+.18*max(h,0)),2))
                        *smoothstep(-.8,.5,h)*(1-smoothstep(1.5,4.8,h));
                    light+=upper*float3(.110,.082,.053)+local*float3(.123,.073,.031);
                }
                return light*distance/14;
            }

            float4 shade(v2f_img i) : SV_Target {
                float3 c=tex2D(_MainTex,i.uv).rgb;
                float z=LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture,i.uv));
                float3 d=normalize(lerp(lerp(_R00.xyz,_R10.xyz,i.uv.x),
                                       lerp(_R01.xyz,_R11.xyz,i.uv.x),i.uv.y));
                float travel=min(z/max(.15,dot(d,_Direction.xyz)),30);
                float3 midpoint=_Eye.xyz+d*(travel*.5);
                float height=lerp(.78,1.4,smoothstep(-7,3,midpoint.y));
                float thin=1-exp(-_Grade.y*max(0,travel-.30)*height);
                float haze=thin*lerp(.58,1.20,smoothstep(-8,2,midpoint.y));
                float glow=max(0,dot(d,normalize(float3(-.18,-.31,.93))));
                float3 air=_Air.rgb*(.76+_Grade.z*pow(glow,7));
                c=(lerp(c,air,saturate(haze))+shafts(d,travel))*exp2(_Grade.x);
                float y=i.uv.y;
                float offset=y<.47 ? lerp(_ShotExposure.x,_ShotExposure.y,smoothstep(.20,.47,y)) :
                                     lerp(_ShotExposure.y,_ShotExposure.z,smoothstep(.47,.73,y));
                return float4(saturate(agx(c)*exp2(offset)),1);
            }
            ENDCG
        }
    }
}
