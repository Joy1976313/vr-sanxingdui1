Shader "Chamber/Editable Stone"
{
    Properties
    {
        _BaseMap ("sRGB base color", 2D) = "white" {}
        _NormalMap ("Tangent-space normal", 2D) = "bump" {}
        _RoughMap ("Linear roughness", 2D) = "white" {}
        _HeightMap ("Linear height", 2D) = "gray" {}
        _Tint ("Tint (linear)", Vector) = (1, 1, 1, 1)
        _Limits ("Roughness range", Vector) = (.45, .85, 0, 0)
        _NormalWeight ("Normal strength", Float) = .7
        _Detail ("Height detail strength", Float) = .03
        _Coat ("Coat weight", Float) = 0
        _Floor ("Floor", Float) = 0
        _BakeMix ("Baked diffuse weight", Range(0,2)) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"
            sampler2D _BaseMap, _NormalMap, _RoughMap, _HeightMap;
            float4 _Tint, _Limits;
            float _NormalWeight, _Detail, _Coat, _Floor, _BakeMix;
            float4 _RoomLightPos[24], _RoomLightColor[24], _RoomLightAim[24], _RoomLightShape[24], _RoomLightRight[24], _RoomLightUp[24];
            float4 _RoomTuning;
            float4 _RoomOrb;
            int _RoomLightCount;
            struct app
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 uv : TEXCOORD0;
                float4 irradiance : COLOR;
            };
            struct v2f
            {
                float4 clip : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 world : TEXCOORD1;
                float3 normal : TEXCOORD2;
                float4 tangent : TEXCOORD3;
                float3 bake : TEXCOORD4;
            };
            v2f vert(app v)
            {
                v2f o;
                o.clip = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld,v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.tangent.xyz = UnityObjectToWorldDir(v.tangent.xyz);
                o.tangent.w = v.tangent.w * unity_WorldTransformParams.w;
                o.uv = v.uv;
                o.bake = max(0, exp2(v.irradiance.rgb * 9.0) - 1.0) / 5.0;
                return o;
            }
            float3 direction(float3 v,float3 fallback)
            {
                float length2=dot(v,v);
                return (length2>1e-8 && length2<1e8) ? v*rsqrt(length2) : fallback;
            }
            half4 frag(v2f i) : SV_Target
            {
                float3 geometric = direction(i.normal,float3(0,1,0));
                float3 tangent = direction(i.tangent.xyz,direction(cross(float3(0,0,1),geometric),float3(1,0,0)));
                float3 bitangent = direction(cross(geometric,tangent),float3(0,0,1)) * (i.tangent.w<0?-1:1);
                float3 mapped = UnpackNormal(tex2D(_NormalMap,i.uv));
                mapped.xy *= _NormalWeight;
                float3 n = direction(tangent*mapped.x + bitangent*mapped.y + geometric*mapped.z,geometric);
                float3 view = direction(_WorldSpaceCameraPos.xyz-i.world,geometric);
                float height = tex2D(_HeightMap,i.uv).r;
                float rough = lerp(_Limits.x,_Limits.y,tex2D(_RoughMap,i.uv).r);
                float3 baseColor = tex2D(_BaseMap,i.uv).rgb * _Tint.rgb;
                baseColor=lerp(baseColor,dot(baseColor,float3(.2126,.7152,.0722)).xxx,.09+_Floor*.09);
                baseColor *= lerp(1,lerp(.38,1,smoothstep(.372,.468,height)),_Floor*.73);
                float grain = lerp(.94,1.04,saturate(height + _Detail));
                float3 fill = 0;
                float3 spec = 0;
                float3 area = 0;
                float3 reflected=reflect(-view,direction(lerp(n,geometric,.66),geometric));
                [loop] for (int k=0;k<_RoomLightCount;k++)
                {
                    float3 delta = _RoomLightPos[k].xyz-i.world;
                    float dist2 = max(.035,dot(delta,delta));
                    float3 l = delta * rsqrt(dist2);
                    float cone = dot(-l,_RoomLightAim[k].xyz);
                    float spread = _RoomLightPos[k].w==1 ? smoothstep(_RoomLightAim[k].w, _RoomLightAim[k].w+.11, cone)
                                 : _RoomLightPos[k].w==2 ? pow(saturate(cone),1.45) : 1;
                    float fade = rcp(dist2 + _RoomLightShape[k].x*_RoomLightShape[k].x*.32);
                    float3 radiant = _RoomLightColor[k].rgb * spread*fade;
                    float nl = saturate(dot(n,l));
                    fill += radiant * nl;
                    float3 h = direction(view+l,geometric);
                    float gloss = rough*rough + _RoomLightShape[k].x * rsqrt(dist2)*.15;
                    float a2 = max(.003,gloss*gloss);
                    float nh = saturate(dot(n,h));
                    float d = nh*nh*(a2-1)+1;
                    float distribution = a2/(3.14159*d*d);
                    float fresnel = .035 + .22*pow(1-saturate(dot(view,h)),5.0);
                    spec += radiant * min(distribution,6) * fresnel * nl;
                    if (_Floor>.5 && _RoomLightPos[k].w==2)
                    {
                        float cosPlane=dot(reflected,_RoomLightAim[k].xyz);
                        float hit=dot(delta,_RoomLightAim[k].xyz)/min(-.012,cosPlane);
                        if (cosPlane<-.02 && hit>0 && hit<15)
                        {
                            float3 q=reflected*hit-delta;
                            float2 halfSize=max(.04,_RoomLightShape[k].xy*.5);
                            float2 spot=float2(dot(q,_RoomLightRight[k].xyz),dot(q,_RoomLightUp[k].xyz));
                            float2 sizeNorm=abs(spot)/(halfSize + rough*rough*hit*.52+.12);
                            float radius=_RoomLightShape[k].z>0 ? max(sizeNorm.x,sizeNorm.y) : length(sizeNorm);
                            float gate=1-smoothstep(.56,1.35,radius);
                            float norm=max(.75,4*halfSize.x*halfSize.y + hit*rough*rough*2);
                            area+= _RoomLightColor[k].rgb*(gate * saturate(-cosPlane)*(.021+.068*fresnel)/norm);
                        }
                    }
                }
                float3 baked = min(i.bake, 24);
                float response = .83 + .25*saturate(dot(n, geometric));
                float3 ambient = float3(.033,.028,.022) * _RoomTuning.y;
                float3 diffuse = baked*_RoomTuning.x*_BakeMix*response + ambient + fill*_RoomTuning.z;
                if (_Floor>.5)
                {
                    float3 towards=_RoomOrb.xyz-i.world;
                    float t=max(0,dot(towards,reflected));
                    float3 miss=towards-reflected*t;
                    float3 q=miss/(.29+.27*rough*t);
                    float glint=exp(-dot(q,q)*2.2) * saturate(2.1-t*.55) * step(.08,t);
                    float bounce=exp(-dot(towards.xz,towards.xz)*1.9);
                    area+=float3(1,.83,.45)*_RoomOrb.w*(glint*.68+bounce*.17);
                }
                float3 color = baseColor * diffuse * grain * (1+_Floor*.29)
                              + min(spec,4.0) * _RoomTuning.w * (1+_Coat) + min(area,4.0) * (1+_Floor*.56);
                return half4(max(0,color),saturate(-mul(UNITY_MATRIX_V,float4(i.world,1)).z/_ProjectionParams.z));
            }
            ENDCG
        }
        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 vert(float4 position:POSITION) : SV_POSITION { return UnityObjectToClipPos(position); }
            float4 frag() : SV_Target { return 0; }
            ENDCG
        }
    }
    Fallback "Diffuse"
}
