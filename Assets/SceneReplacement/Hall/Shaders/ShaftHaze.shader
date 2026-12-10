Shader "Sanxingdui/Depth-aware shaft haze"
{
    Properties
    {
        _HazeColor("Gallery haze, linear light", Color) = (0.48, 0.54, 0.62, 1)
        _HazeDensity("Gallery extinction per meter", Range(0,0.1)) = 0.023
        _RayColor("Shaft scattering, linear light", Color) = (0.60, 0.68, 0.80, 1)
        _RayStrength("Shaft scattering gain", Range(0,0.2)) = 0.057
        _EntryDensity("Threshold drifting haze", Range(0,0.35)) = 0.105
        _WaterFill("Water reflected ambient floor", Range(0,0.03)) = 0.008
        _EmberReflections("Flame ripple radiance", Range(0,0.28)) = 0.11
    }
    HLSLINCLUDE
    #pragma target 4.5
    #pragma vertex Vert
    #pragma fragment Frag
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RenderPass/CustomPass/CustomPassCommon.hlsl"
    float4 _HazeColor, _RayColor;
    float _HazeDensity, _RayStrength, _EntryDensity, _WaterFill, _EmberReflections;

    float Shaft(float3 p, float3 start, float3 finish, float tip, float base)
    {
        float3 axis = finish - start;
        float t = dot(p - start, axis) / dot(axis, axis);
        float3 crossSection = p - lerp(start, finish, t);
        float radius = lerp(tip, base, saturate(t));
        float falloff = 1 - smoothstep(0.02, 1.0, length(crossSection) / radius);
        float breakup = 0.87 + 0.12 * sin(p.y * 1.76 + p.x * 8.2) * sin(p.z * 4.1 - p.y * .50);
        return falloff * smoothstep(0, 0.063, t) * (1 - smoothstep(0.32, 0.87, t)) * breakup;
    }

    float4 Frag(Varyings i) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
        float depth = LoadCameraDepth(i.positionCS.xy);
        PositionInputs pos = GetPositionInput(i.positionCS.xy, _ScreenSize.zw, depth, UNITY_MATRIX_I_VP, UNITY_MATRIX_V);
        float3 eye = _WorldSpaceCameraPos;
        float3 surfacePosition = GetAbsolutePositionWS(pos.positionWS);
        float3 path = surfacePosition - eye;
        float stop = min(43, length(path));
        float3 ray = normalize(path);
        float dt = stop / 28.0;
        float remaining = 1;
        float3 rgb = 0;

        [loop]
        for (int k = 0; k < 28; ++k)
        {
            float3 p = eye + ((k + 0.5) * dt) * ray;
            float height = smoothstep(2.75, 8.6, p.y) * (1 - smoothstep(17.8, 21.3, p.y));
            float chamber = (1 - smoothstep(7.6, 10.7, abs(p.x))) * smoothstep(-9.8, -5.5, p.z)
                * (1 - smoothstep(8.1, 12.3, p.z));
            float drift = sin(1.2 * p.x + .74 * p.y + .61 * p.z)
                        * sin(.92 * p.x - 1.1 * p.y + .67 * p.z);
            float upper = smoothstep(4.0, 12.0, p.y);
            float sigma = _HazeDensity * height * chamber * (.73 + .19 * drift + upper * .47);
            float entrance = (1 - smoothstep(1.25, 2.85, abs(p.x))) * (1 - smoothstep(.15, 1.39, p.y))
                * smoothstep(-18.6, -15.6, p.z) * (1 - smoothstep(-13.6, -11.35, p.z));
            float entryVisible = 1 - smoothstep(-14.3, -12.6, eye.z);
            float entry = _EntryDensity * entrance * entryVisible * (.60 + .4 * drift);
            float density = sigma + entry;
            float a = 1 - exp(-dt * density);
            float3 fogColor = (_HazeColor.rgb * sigma + _RayColor.rgb * entry * .50) / max(.001, density);
            float beams = Shaft(p, float3(-1.41, 19.53, 1.72), float3(-.49, 1.2, .52), .39, 1.26)
                       + Shaft(p, float3(.19, 19.55, 2.23), float3(.19, .56, 1.43), .54, 1.20)
                       + .75 * Shaft(p, float3(1.73, 19.50, 2.45), float3(2.25, 1.06, .89), .33, 1.19);
            rgb += remaining * (a * fogColor + beams * _RayStrength * dt * _RayColor.rgb);
            remaining *= 1 - a;
        }
        // Additional rough-surface warm glints, constrained by the sampled basin depth.
        float water = (1 - smoothstep(.018, .082, abs(surfacePosition.y + .361)))
                    * smoothstep(1.25, 1.65, abs(surfacePosition.x))
                    * (1 - smoothstep(9.6,11.15,abs(surfacePosition.x)));
        if(water > 0.001)
        {
            float3 q = surfacePosition;
            float eyeDistance = max(.15, q.z - eye.z);
            float theta = (q.x - eye.x) / eyeDistance;
            float dz = max(.1, 4.8 - eye.z);
            float thetaL = (-6.25 - eye.x) / dz;
            float thetaR = ( 6.25 - eye.x) / dz;
            float zPeak = eye.z + dz * (eye.y + .361) / (eye.y + .89 + .722);
            float vertical = 1 - smoothstep(.85, 5.90, abs(q.z - zPeak));
            float uneven = sin(q.z * 43.0 + 2.8 * sin(q.x * 12.7 + q.z * 7.0))
                         + .54 * sin(q.z * 117.0 - q.x * 26.0) + .37 * sin(q.z * 68.3 + q.x * 9.6);
            float shimmer = pow(saturate(.50 + .29 * uneven),2.4);
            float offset = .006 * sin(q.z * 31.0 + sin(q.z * 15.0) * 1.4);
            float bars = exp(-pow((theta-thetaL+offset)/.0155,2.0))
                       + exp(-pow((theta-thetaR-offset)/.0155,2.0));
            rgb += water * remaining * (_WaterFill * float3(.44,.57,.81)
                 + bars * vertical * shimmer * _EmberReflections * float3(1.0,.61,.34));
        }
        return float4(rgb, 1 - remaining);
    }
    ENDHLSL
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" }
        Pass
        {
            Name "Depth-aware shaft haze"
            ZTest Always ZWrite Off Cull Off
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            ENDHLSL
        }
    }
    Fallback Off
}




