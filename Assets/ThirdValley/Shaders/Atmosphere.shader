Shader "Hidden/Sanxingdui/Atmosphere"
{
    Properties
    {
        [HideInInspector] _MainTex ("Source color", 2D) = "black" {}
        [HideInInspector] _BloomTex ("Bloom", 2D) = "black" {}
        [HideInInspector] _Agx ("AgX LUT", 2D) = "white" {}
        [HideInInspector] _FogGrid ("World-space density", 3D) = "" {}
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex, _Agx, _BloomTex;
        UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
        sampler3D _FogGrid;
        float4 _MainTex_TexelSize, _BloomTex_TexelSize;
        float3 _RayForward, _RayRight, _RayUp, _Origin, _MinWorld, _MaxWorld;
        float4 _Settings, _Finish, _CloudColor;
        float2 atlasCoord(float2 p,float slice) { return (float2(slice*33+p.x,p.y)+.5)/float2(1089,33); }
        float3 grade(float3 c) {
            float3 p=saturate(log2(max(c,0)*64+1)/11.)*32.;
            float lo=floor(p.z);
            float3 a=tex2D(_Agx,atlasCoord(p.xy,lo)).rgb;
            float3 b=tex2D(_Agx,atlasCoord(p.xy,min(32.,lo+1))).rgb;
            float3 srgb=lerp(a,b,frac(p.z));
            return lerp(srgb/12.92,pow((srgb+.055)/1.055,2.4),step(.04045,srgb));
        }
        float2 fogAt(float3 p) {
            float3 uv=(p-_MinWorld)/(_MaxWorld-_MinWorld);
            return tex3Dlod(_FogGrid,float4(saturate(uv),0)).rg;
        }
        float4 fogImage(v2f_img i):SV_Target {
            float2 depthUV=i.uv;
            #if UNITY_UV_STARTS_AT_TOP
            if (_MainTex_TexelSize.y<0) depthUV.y=1-depthUV.y;
            #endif
            float3 ray=normalize(_RayForward+(depthUV.x*2-1)*_RayRight+(depthUV.y*2-1)*_RayUp);
            float sampleDepth=SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture,depthUV);
            float eye=LinearEyeDepth(sampleDepth);
            // Prefer the closest neighboring opaque sample at subpixel relief edges.
            // This prevents atmospheric color bleeding through castle railings and thin castings.
            float2 px=abs(_MainTex_TexelSize.xy)*1.10;
            eye=min(eye,LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture,depthUV+float2(px.x,0))));
            eye=min(eye,LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture,depthUV-float2(px.x,0))));
            eye=min(eye,LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture,depthUV+float2(0,px.y))));
            eye=min(eye,LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture,depthUV-float2(0,px.y))));
            float geom=eye/max(.001,dot(ray,_RayForward));
            float3 skyOrRock=tex2D(_MainTex,i.uv).rgb;
            float aerial=smoothstep(58,360,geom)*_Settings.z*(eye<_Finish.z*.98);
            skyOrRock=lerp(skyOrRock,float3(.22,.246,.34),aerial);
            float3 inv=1.0/(ray+1e-8);
            float3 p0=(_MinWorld-_Origin)*inv,p1=(_MaxWorld-_Origin)*inv;
            float3 lo=min(p0,p1),hi=max(p0,p1);
            float tNear=max(0,max(lo.x,max(lo.y,lo.z)));
            float tFar=min(geom,min(hi.x,min(hi.y,hi.z)));
            if (tFar<=tNear) return float4(skyOrRock,1);
            const int steps=72;
            float stepSize=(tFar-tNear)/steps;
            float jitter=frac(sin(dot(i.pos.xy,float2(12.9898,78.233)))*43758.54)*.58+.21;
            float3 sum=0;
            float Tr=1;
            [loop] for(int n=0;n<steps;n++){
                float t=tNear+stepSize*(n+jitter);
                float3 p=_Origin+t*ray;
                float2 fields=fogAt(p)*_Settings.xy;
                float sigma=fields.x+fields.y;
                if(sigma<.00010) continue;
                float3 sunDir=float3(.32,.42,.85);
                float2 fTop=fogAt(p+sunDir*9)*_Settings.xy;
                float two=fTop.x+fTop.y;
                float hilight=saturate((sigma-two)*9+.44);
                float ground=saturate((p.y+54)/57);
                float3 shade=lerp(float3(.082,.114,.192),float3(.39,.44,.55),hilight*.68+ground*.15);
                float3 color=lerp(shade,shade*(_CloudColor.rgb/float3(.25,.30,.42)),saturate(_Finish.w));
                float alpha=1-exp(-sigma*stepSize);
                sum+=Tr*alpha*color*_Settings.w;
                Tr*=1-alpha;
                if(Tr<.012) break;
            }
            return float4(skyOrRock*Tr+sum,1);
        }
        float3 threshold(float3 color) { return color*saturate((max(color.r,max(color.g,color.b))-1.1)/1.2); }
        float4 bloomImage(v2f_img i):SV_Target {
            float2 d=abs(_MainTex_TexelSize.xy)*2.25;
            float3 c=threshold(tex2D(_MainTex,i.uv).rgb)*.32;
            c+=threshold(tex2D(_MainTex,i.uv+d).rgb)*.17;
            c+=threshold(tex2D(_MainTex,i.uv-d).rgb)*.17;
            c+=threshold(tex2D(_MainTex,i.uv+float2(d.x,-d.y)).rgb)*.17;
            c+=threshold(tex2D(_MainTex,i.uv+float2(-d.x,d.y)).rgb)*.17;
            return float4(c,1);
        }
        float4 finished(v2f_img i):SV_Target {
            float2 d=abs(_BloomTex_TexelSize.xy)*2.8;
            float3 h=tex2D(_BloomTex,i.uv).rgb*.38;
            h+=tex2D(_BloomTex,i.uv+float2(d.x,0)).rgb*.155;
            h+=tex2D(_BloomTex,i.uv-float2(d.x,0)).rgb*.155;
            h+=tex2D(_BloomTex,i.uv+float2(0,d.y)).rgb*.155;
            h+=tex2D(_BloomTex,i.uv-float2(0,d.y)).rgb*.155;
            float3 c=(tex2D(_MainTex,i.uv).rgb+h*_Finish.x)*_Finish.y;
            return float4(grade(c),1);
        }
        ENDCG
        Pass {
            CGPROGRAM
            #pragma target 4.0
            #pragma vertex vert_img
            #pragma fragment fogImage
            ENDCG
        }
        Pass {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert_img
            #pragma fragment bloomImage
            ENDCG
        }
        Pass {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert_img
            #pragma fragment finished
            ENDCG
        }
    }
}

