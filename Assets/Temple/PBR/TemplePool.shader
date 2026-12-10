Shader "Bronze Gate/Temple Pool"
{
    Properties
    {
        _Lamp0 ("Lamp 0", Vector) = (0,0,0,0)
        _Lamp1 ("Lamp 1", Vector) = (0,0,0,0)
        _Lamp2 ("Lamp 2", Vector) = (0,0,0,0)
        _Lamp3 ("Lamp 3", Vector) = (0,0,0,0)
        [Normal] _Ripples ("Puddle normal (Unity sample)", 2D) = "bump" {}
        [Normal] _FineRipples ("Fine normal", 2D) = "bump" {}
        _Sky ("Skylight patch (world position)", Vector) = (0,0,0,0)
        _HallReflection ("Baked hall reflection", Cube) = "" {}
        _Surface ("Surface", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+15" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _Lamp0, _Lamp1, _Lamp2, _Lamp3;
            float4 _Sky;
            float _Surface;
            CBUFFER_END
            float _TempleLakeReviewTime;
            float _TempleLakeReviewEnabled;
            TEXTURE2D(_Ripples); SAMPLER(sampler_Ripples);
            TEXTURE2D(_FineRipples); SAMPLER(sampler_FineRipples);
            TEXTURECUBE(_HallReflection); SAMPLER(sampler_HallReflection);
            struct A { float4 vertex:POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 vertex:SV_POSITION; float3 world:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            V Vert(A i)
            {
                V o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.world=TransformObjectToWorld(i.vertex.xyz);
                o.vertex=TransformWorldToHClip(o.world);
                return o;
            }
            half Glint(float3 p,float3 reflection,float3 lamp,float ripple)
            {
                float3 dir=normalize(lamp-p);
                float2 offset=reflection.xz-dir.xz;
                return exp(-dot(offset*float2(19,6),offset*float2(19,6)))*ripple;
            }
            half4 Frag(V i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 p=i.world;
                float3 camera=GetCameraPositionWS();
                float distanceToEye=distance(camera,p);
                float3 eye=normalize(camera-p);
                float2 basis=p.xz;
                const float2x2 turn=float2x2(.743,-.669,.669,.743);
                float time=lerp(_Time.y,_TempleLakeReviewTime,_TempleLakeReviewEnabled);
                float2 uvA=basis*.73+time*float2(.016,.031);
                float2 uvB=mul(turn,basis)*1.64+float2(.38,.59)-time*float2(.021,.010);
                half2 a=UnpackNormal(SAMPLE_TEXTURE2D(_Ripples,sampler_Ripples,uvA)).xy;
                half2 b=mul(transpose(turn),UnpackNormal(SAMPLE_TEXTURE2D(_FineRipples,sampler_FineRipples,uvB)).xy);
                float fineFade=1-smoothstep(3,17,distanceToEye);
                float broadFade=lerp(1,.2,smoothstep(9,30,distanceToEye));
                float2 r=a*.052*broadFade+b*.035*fineFade;
                float3 n=normalize(float3(r.x,1,r.y));
                float3 reflected=reflect(-eye,n);
                half shimmer=saturate(.53+.65*a.x+.38*b.y*fineFade);
                half warmth=Glint(p,reflected,_Lamp0.xyz,shimmer)+Glint(p,reflected,_Lamp1.xyz,shimmer)
                           +Glint(p,reflected,_Lamp2.xyz,shimmer)+Glint(p,reflected,_Lamp3.xyz,shimmer);
                float fresnel=pow(saturate(1-eye.y),4);
                float rawDepth=SampleSceneDepth(GetNormalizedScreenSpaceUV(i.vertex));
                float depth=max(0,LinearEyeDepth(rawDepth,_ZBufferParams)+TransformWorldToView(p).z);
                float verticalDepth=depth*max(.16,eye.y);
                float clarity=1-exp(-verticalDepth*1.10);
                float2 offset=float2(abs(p.x)-abs(_Sky.x),p.z-_Sky.z)*float2(.34,.31);
                float poolLight=exp(-dot(offset,offset)*1.5);
                float flecks=pow(saturate(.59+a.y*1.18+b.x*.86*fineFade),5)*lerp(.22,1,fineFade);
                half3 tint=lerp(half3(.014,.057,.060),half3(.008,.026,.034),fresnel);
                tint+=poolLight*(half3(.021,.105,.116)+flecks*half3(.24,.61,.59));
                tint+=warmth*half3(.26,.123,.043);
                half3 reflectedHall=SAMPLE_TEXTURECUBE_LOD(_HallReflection,sampler_HallReflection,reflected,1.35+broadFade*.18).rgb;
                float reflectance=.045+.79*pow(saturate(1-dot(n,eye)),4);
                tint+=reflectedHall*reflectance*1.25;
                float edge=1-smoothstep(.02,.15,verticalDepth);
                tint+=edge*half3(.045,.072,.073)*(.62+.38*shimmer);
                return half4(tint, saturate(.25+clarity*.43+reflectance*.30+warmth*.13));
            }
            ENDHLSL
        }
    }
}
