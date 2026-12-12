Shader "Sanxingdui/Double Sided Surface"
{
    Properties
    {
        _Color ("Linear albedo tint", Color) = (1,1,1,1)
        _MainTex ("Color", 2D) = "white" {}
        _Glossiness ("Smoothness", Range(0,1)) = 0.42
        _Metallic ("Metallic", Range(0,1)) = 0.0
        [HDR] _EmissionColor ("Emission", Color) = (0,0,0,1)
        _Opacity ("Opacity", Range(0,1)) = 1
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Cull Off
        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf Standard fullforwardshadows addshadow
        sampler2D _MainTex;
        float4 _Color, _EmissionColor;
        half _Glossiness, _Metallic, _Opacity;
        struct Input { float2 uv_MainTex; float facing : VFACE; };
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            float4 c=tex2D(_MainTex,i.uv_MainTex)*_Color;
            float edge=smoothstep(0,.14,min(i.uv_MainTex.x,1.-i.uv_MainTex.x));
            if (_Opacity<.999) clip(_Opacity*edge - .15);
            o.Albedo=c.rgb;
            o.Normal=float3(0,0,i.facing>0?1:-1);
            o.Smoothness=_Glossiness;
            o.Metallic=_Metallic;
            o.Emission=_EmissionColor.rgb;
            o.Alpha=1;
        }
        ENDCG
    }
    Fallback "Diffuse"
}

