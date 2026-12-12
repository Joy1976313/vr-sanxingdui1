Shader "Solar Well/PBR Surface"
{
    Properties
    {
        _MainTex ("Base color", 2D) = "white" {}
        _NormalTex ("Tangent normal", 2D) = "bump" {}
        _RoughTex ("Roughness", 2D) = "white" {}
        _MetalTex ("Metalness", 2D) = "black" {}
        _HeightTex ("Height", 2D) = "black" {}
        _Tint ("Material tint (linear)", Vector) = (1,1,1,1)
        _EmissionLinear ("Emission (linear)", Vector) = (0,0,0,0)
        _Modes ("Image, rock, scan, map scale", Vector) = (0,0,0,1)
        _Maps ("Normal, roughness, metal, height", Vector) = (0,0,0,0)
        _Surface ("Roughness, metallic, moss, lichen", Vector) = (.6,0,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull Off
        CGPROGRAM
        #pragma surface surface Standard fullforwardshadows addshadow
        #pragma target 3.0
        sampler2D _MainTex, _NormalTex, _RoughTex, _MetalTex, _HeightTex;
        float4 _Tint, _EmissionLinear, _Modes, _Maps, _Surface;
        struct Input { float2 uv_MainTex; float3 worldPos; float4 color : COLOR; };

        float hash(float3 v) {
            v=frac(v*.3183099+.19)*17;
            return frac(v.x*v.y*v.z*(v.x+v.y+v.z));
        }
        float noise(float3 p) {
            float3 a=floor(p), f=frac(p);
            f=f*f*(3-2*f);
            return lerp(
                lerp(lerp(hash(a),hash(a+float3(1,0,0)),f.x),
                     lerp(hash(a+float3(0,1,0)),hash(a+float3(1,1,0)),f.x),f.y),
                lerp(lerp(hash(a+float3(0,0,1)),hash(a+float3(1,0,1)),f.x),
                     lerp(hash(a+float3(0,1,1)),hash(a+float3(1,1,1)),f.x),f.y),f.z);
        }

        void surface(Input i,inout SurfaceOutputStandard o) {
            float2 uv=i.uv_MainTex*_Modes.w;
            float3 image=tex2D(_MainTex,uv).rgb;
            float3 rgb=lerp(_Tint.rgb,image,_Modes.x);
            float fine=noise(i.worldPos*23);
            if (_Modes.y>.5) {
                float lum=dot(image,float3(.2126,.7152,.0722));
                image=lerp(lum.xxx,image,.26);
                rgb=image*lerp(1,_Tint.rgb,.77)*lerp(1,i.color.rgb,.90);
                float mid=noise(i.worldPos*6.33);
                float n=mid*.52+fine*.48;
                rgb=lerp(rgb,lerp(float3(.11,.125,.095),float3(.45,.50,.41),fine),
                         _Surface.w*.49*smoothstep(.63,.75,n));
                float m=noise(i.worldPos*1.52)*.75+fine*.25;
                float lower=lerp(.36,1,smoothstep(-13,-8,i.worldPos.y));
                rgb=lerp(rgb,lerp(float3(.008,.017,.0025),float3(.072,.124,.010),fine),
                         _Surface.z*.60*lower*smoothstep(.59,.76,m));
            }
            else if (_Modes.x<.5 && _Surface.z>.01) {
                float strength=noise(i.worldPos*8)*.82+fine*.18;
                rgb=lerp(rgb,float3(.042,.15,.087),smoothstep(.39,.73,strength)*_Surface.z);
            }
            if (_Modes.x>.5 && _Modes.y<.5 && _Modes.z<.5)
                rgb=image*float3(1.12,1.83,.63)+fine*float3(.010,.024,.003);
            o.Albedo=rgb;
            float rough=tex2D(_RoughTex,uv).g;
            float adjusted=lerp(_Surface.x-.30,_Surface.x+.10,rough);
            o.Smoothness=1-saturate(lerp(_Surface.x,lerp(adjusted,rough,_Modes.z),_Maps.y));
            o.Metallic=lerp(_Surface.y,tex2D(_MetalTex,uv).b,_Maps.z);
            o.Normal=normalize(lerp(float3(0,0,1),UnpackNormal(tex2D(_NormalTex,uv)),_Maps.x*.83));
            o.Occlusion=lerp(1,tex2D(_RoughTex,uv).r,_Modes.z*_Maps.y*.60);
            o.Emission=_EmissionLinear.rgb;
            o.Alpha=1;
        }
        ENDCG
    }
    Fallback "Diffuse"
}
