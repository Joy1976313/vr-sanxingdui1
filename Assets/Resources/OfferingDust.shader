Shader "Sanxingdui/OfferingDust" {
 SubShader {
  Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
  Pass {
   Blend SrcAlpha One
   ZWrite Off Cull Off
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   struct V {float4 pos:POSITION; float2 uv:TEXCOORD0; half4 col:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
   struct F {float4 pos:SV_POSITION; float2 uv:TEXCOORD0; half4 col:COLOR; UNITY_VERTEX_OUTPUT_STEREO };
   F vert(V v){
    F o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    o.pos=TransformObjectToHClip(v.pos.xyz); o.uv=v.uv*2-1; o.col=v.col; return o;
   }
   half4 frag(F i):SV_Target{
    float r=dot(i.uv,i.uv);
    return half4(i.col.rgb,i.col.a*(exp(-32*r)+.23*exp(-5*r))*saturate(1-r));
   }
   ENDHLSL
  }
 }
}
