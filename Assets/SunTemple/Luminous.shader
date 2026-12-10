Shader "Chamber/Luminous Surfaces"
{
    Properties
    {
        _Glow ("Emission (linear)", Vector) = (1, .8, .4, 1)
        _Power ("Emission strength", Float) = 2
        _Orb ("Textured orb", Float) = 0
        _Dust ("Dust", Float) = 0
        _Zwrite ("Depth write", Float) = 1
        _Dest ("Destination blend", Float) = 0
        _SrcAlphaBlend ("Source alpha blend", Float) = 1
        _DstAlphaBlend ("Destination alpha blend", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            Blend One [_Dest], [_SrcAlphaBlend] [_DstAlphaBlend]
            Cull Off
            ZWrite [_Zwrite]
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Glow;
            float _Power, _Orb, _Dust;
            struct app { float4 vertex:POSITION; float3 normal:NORMAL; };
            struct v2f { float4 clip:SV_POSITION; float3 world:TEXCOORD0; float3 norm:TEXCOORD1; };
            v2f vert(app v)
            {
                v2f o;
                o.clip=UnityObjectToClipPos(v.vertex);
                o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
                o.norm=UnityObjectToWorldNormal(v.normal);
                return o;
            }
            half4 frag(v2f i):SV_Target
            {
                float facing=1-abs(dot(normalize(i.norm),normalize(_WorldSpaceCameraPos-i.world)));
                float webs=sin(i.world.x*95+2*sin(i.world.y*83))*sin(i.world.z*126+3*sin(i.world.x*71));
                float marble=lerp(.64,1.19,smoothstep(-.33,.70,webs));
                float3 rgb=_Glow.rgb*_Power*lerp(1,(marble+facing*facing*1.8),_Orb);
                float z=saturate(-mul(UNITY_MATRIX_V,float4(i.world,1)).z/_ProjectionParams.z);
                return half4(rgb*(1-_Dust*.37),z);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
