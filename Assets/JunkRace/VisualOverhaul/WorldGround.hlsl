// Shared by the four biome layers, the extra yard layer and the distant basemap.
#pragma target 3.0
#pragma vertex SplatmapVert
#pragma fragment IslandFragment
#pragma multi_compile_instancing
#pragma instancing_options assumeuniformscaling nomatrices nolightprobe nolightmap
#pragma multi_compile_fragment _ _ALPHATEST_ON
#pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
#pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
#pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
#pragma multi_compile _ _CLUSTER_LIGHT_LOOP
#pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
#pragma multi_compile _ _TERRAIN_INSTANCED_PERPIXEL_NORMAL

#define _SPECULARHIGHLIGHTS_OFF 1
#define _ENVIRONMENTREFLECTIONS_OFF 1
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl"

#include "IslandGround.hlsl"

// Keep URP layer blending, holes, additive yards and distant basemaps intact.
void IslandFragment(Varyings input, out half4 color : SV_Target0)
{
    SplatmapFragment(input, color);
    Light sun = GetMainLight();
    if (_JR_IslandUV.x <= 0) return;
    float3 p = input.positionWS;
    half3 n = normalize(input.normal.xyz);
    #if !defined(TERRAIN_SPLAT_ADDPASS)
        // Expose broken rock faces on steep road cuts without changing collision.
        half rock = 1 - smoothstep(.48,.86,n.y);
        float2 wall = float2(p.x + p.z * .72 - p.y * .36, p.y + p.z * .2);
        half slab = SAMPLE_TEXTURE2D(_JR_IslandGrain,sampler_JR_IslandGrain,wall * float2(.027,.011)).a;
        half rib = SAMPLE_TEXTURE2D(_JR_IslandGrain,sampler_JR_IslandGrain,wall * float2(.075,.038)).a;
        half light = saturate(dot(n, sun.direction));
        half3 bounce = half3(.062,.074,.108) * saturate(sun.color.r);
        half3 granite = bounce + half3(.22,.188,.16) * light * sun.color;
        color.rgb = lerp(color.rgb, granite * (.57 + slab * .65 + rib * .23), rock * .74);
    #endif
    color.rgb *= IslandGroundLight(p, sun.direction);
}
