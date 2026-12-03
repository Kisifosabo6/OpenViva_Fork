#ifndef ANIME_COMMON_INCLUDED
#define ANIME_COMMON_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

TEXTURE2D(_GlobalDirtTex);
SAMPLER(sampler_GlobalDirtTex);

float ScreenChannel(float a, float b)
{
    return 1.0 - (1.0 - a) * (1.0 - b);
}

float3 ScreenColor(float3 a, float3 b)
{
    return float3(ScreenChannel(a.r, b.r), ScreenChannel(a.g, b.g), ScreenChannel(a.b, b.b));
}

float3 SoftenLightTint(float3 lightColor, float chromaRetention)
{
    float lum = dot(lightColor, float3(0.2126, 0.7152, 0.0722));
    return lerp(lum.xxx, lightColor, chromaRetention);
}

float AnimeComputeCelFactor(float ndotl, float atten, float threshold, float feather)
{
    float halfLambert = ndotl * 0.5 + 0.5;
    float lit = halfLambert * lerp(0.55, 1.0, atten);
    return smoothstep(threshold - feather, threshold + feather, lit);
}

float3 ApplyColorFromLight(float3 a, float3 mainLightColor, float cel, float camRim, float worldRim)
{
    float3 softLight = SoftenLightTint(mainLightColor, 0.35);
    float lightRim = saturate(3.0 - camRim * 6.0) * worldRim * cel * 0.15;
    camRim = 1.0 - saturate(camRim + 0.35);
    camRim *= camRim;
    a *= saturate(1.0 - camRim * 0.25); // subtle silhouette/crease darkening
    a += softLight * cel * 0.08;        // gentle directional lift without blowing out
    a += softLight * lightRim;          // shadow-attenuated rim
    return min(a, 1.05);
}

float3 ApplyGradualDirt(float3 col, float amount, float2 uv)
{
    float4 dirt = SAMPLE_TEXTURE2D(_GlobalDirtTex, sampler_LinearRepeat, uv * 7.0);
    return lerp(col, dirt.rgb, smoothstep(0.0, dirt.a, amount) * 0.9);
}

float3 AnimeCalculateAmbience(float3 worldPos, float3 worldNorm, float3 ambient, float3 mainLightColor, float cel, float3 toonAmbience)
{
    float3 additionalLightsColor = 0;
#if defined(_ADDITIONAL_LIGHTS)
    uint pixelLightCount = GetAdditionalLightsCount();
    for (uint lightIndex = 0u; lightIndex < pixelLightCount; ++lightIndex)
    {
        Light light = GetAdditionalLight(lightIndex, worldPos);
        float3 toLight = light.direction;
        float ndotl = max(0.0, dot(toLight, worldNorm));
        float stepped = smoothstep(0.25, 0.45, ndotl);
        float diff = (0.15 + stepped * 0.75) * (light.distanceAttenuation * light.shadowAttenuation);
        additionalLightsColor += light.color * diff;
    }
#endif

    // Maintain a readable indoor floor so doll skin matches lilToon clothing brightness
    float3 softAmbient = max(SoftenLightTint(ambient, 0.30), float3(0.55, 0.55, 0.55));
    float3 softMainLight = SoftenLightTint(mainLightColor, 0.35);
    float3 ambience = additionalLightsColor + softAmbient + softMainLight * (cel * 0.45) + toonAmbience;
    return min(ambience, 1.05);
}

#endif
