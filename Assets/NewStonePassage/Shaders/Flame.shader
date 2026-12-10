Shader "Passage/Flame" {
 Properties {
  _Ramp ("Flame colors", 2D) = "white" {}
  _Strength ("Emission", Float) = 4
 }
 SubShader {
  Tags { "Queue"="Transparent+4" "RenderType"="Transparent" }
  Blend SrcAlpha One
  ZWrite Off
  Cull Off
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #include "UnityCG.cginc"
   sampler2D _Ramp;
   float _Strength;
   float4 frag(v2f_img i) : SV_Target {
    float alpha=smoothstep(.14,.88,i.uv.x)*.52;
    return float4(tex2D(_Ramp,float2(i.uv.y,.5)).rgb*_Strength,alpha);
   }
   ENDCG
  }
 }
}
