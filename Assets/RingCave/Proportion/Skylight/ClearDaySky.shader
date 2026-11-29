Shader "Ring Cave/Clear Day Sky"
{
 Properties { _Cloud ("High cloud", 2D) = "gray" {} }
 SubShader
 {
  Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
  Cull Off ZWrite Off
  Pass
  {
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma multi_compile_instancing
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   struct Input {float4 pos:POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID};
   struct Output {float4 pos:SV_POSITION; float3 ray:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO};
   TEXTURE2D(_Cloud); SAMPLER(sampler_Cloud);
   Output vert(Input v)
   {
      Output o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
      o.pos=TransformObjectToHClip(v.pos.xyz);o.ray=v.pos.xyz;return o;
   }
   half4 frag(Output i):SV_Target
   {
      float3 d=normalize(i.ray);
      float altitude=saturate(d.y);
      float3 color=lerp(float3(.52,.73,.90),float3(.054,.30,.70),pow(altitude,.58));
      float2 uv=d.xz/max(.15,altitude+.21);
      float cloud=SAMPLE_TEXTURE2D(_Cloud,sampler_Cloud,uv*float2(.78,1.8)+float2(.22,.17)).r;
      float wisps=smoothstep(.19,.40,cloud)*smoothstep(.06,.28,altitude);
      return half4(lerp(color,float3(.75,.87,.98),wisps*.50),1);
   }
   ENDHLSL
  }
 }
}
