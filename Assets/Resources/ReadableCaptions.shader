Shader "Sanxingdui/ReadableCaptions" {
Properties {
 [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
 _Color ("Tint", Color) = (1,1,1,1)
}
SubShader {
 Tags {"Queue"="Overlay+90" "RenderType"="Transparent" "IgnoreProjector"="True"}
 Cull Off ZWrite Off ZTest Always
 Blend SrcAlpha OneMinusSrcAlpha
 Pass {
 CGPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #pragma multi_compile_instancing
 #include "UnityCG.cginc"
 struct InputData {float4 vertex:POSITION;float2 uv:TEXCOORD0;fixed4 color:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
 struct OutData {float4 vertex:SV_POSITION;float2 uv:TEXCOORD0;fixed4 color:COLOR; UNITY_VERTEX_OUTPUT_STEREO };
 sampler2D _MainTex;
 fixed4 _TextureSampleAdd, _Color;
 OutData vert(InputData v){
 OutData o;
 UNITY_SETUP_INSTANCE_ID(v);
 UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
 o.vertex=UnityObjectToClipPos(v.vertex);o.color=v.color*_Color;o.uv=v.uv;return o;
 }
 fixed4 frag(OutData i):SV_Target {return (tex2D(_MainTex,i.uv)+_TextureSampleAdd)*i.color;}
 ENDCG
 }
}
}
