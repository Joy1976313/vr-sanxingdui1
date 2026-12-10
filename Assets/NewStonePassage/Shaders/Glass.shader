Shader "Passage/Historic Glass" {
 Properties { _Strength ("Emission", Float) = 1.2 }
 SubShader {
  Cull Off
  Pass {
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #include "UnityCG.cginc"
   float _Strength;
   struct V { float4 p:SV_POSITION; float3 w:TEXCOORD0; };
   V vert(appdata_base i) { V o; o.p=UnityObjectToClipPos(i.vertex); o.w=mul(unity_ObjectToWorld,i.vertex).xyz; return o; }
   float hash(float2 p) { return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453); }
   float smoothNoise(float2 p) {
    float2 j=floor(p), f=smoothstep(0,1,frac(p));
    return lerp(lerp(hash(j),hash(j+float2(1,0)),f.x),lerp(hash(j+float2(0,1)),hash(j+1),f.x),f.y);
   }
   float4 frag(V i):SV_Target {
    float2 p=i.w.xy;
    float n=smoothNoise(p*36)*.71+smoothNoise(p*121)*.29;
    float3 c=lerp(float3(.037,.070,.033),float3(.46,.60,.37),smoothstep(.22,.79,n));
    return float4(c*_Strength,1);
   }
   ENDCG
  }
 }
}
