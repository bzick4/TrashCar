Shader "JunkRace/Visual Overhaul/Alpine Medium"
{
    Properties
    {
        [HideInInspector] _LandscapeSurface ("Road and meadow", Vector) = (0,0,0,0)
        _Canopy ("Pine shadows", 2D) = "black" {}
        _Grain ("Surface grain", 2D) = "gray" {}
        [HideInInspector] _BaseMap ("Base", 2D) = "white" {}
        [HideInInspector] _BaseColor ("Tint", Color) = (1,1,1,1)
        [HideInInspector] _Cutoff ("Cutoff", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #include "../Shaders/ToonInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "AlpineLight.hlsl"
            #include "../Shaders/AtmosphereCommon.hlsl"
            TEXTURE2D(_Canopy);
            SAMPLER(sampler_Canopy);
            TEXTURE2D(_Grain);
            SAMPLER(sampler_Grain);
            struct Input
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                half4 color : COLOR;
                // Ground: signed offset and half-width. Ridges: height and biome.
                float2 mask : TEXCOORD0;
                float2 relief : TEXCOORD1;
            };
            struct Output
            {
                float4 clipPos : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 color : COLOR;
                float2 mask : TEXCOORD2;
                half2 relief : TEXCOORD3;
            };
            Output Vert(Input v)
            {
                Output o;
                o.world = TransformObjectToWorld(v.position.xyz);
                o.clipPos = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.color = v.color;
                o.mask = v.mask;
                o.relief = saturate(v.relief);
                return o;
            }
            half Noise(float2 uv)
            {
                return SAMPLE_TEXTURE2D(_Grain, sampler_Grain, uv).r - 0.5h;
            }
            half FaceTone(float2 uv)
            {
                return SAMPLE_TEXTURE2D(_Grain, sampler_Grain, uv).a - 0.5h;
            }
            half3 PaintedMetal(float2 uv)
            {
                // A continuous band around the outside of the tub, projected in metres.
                half speck = Noise(uv * 0.48);
                half mottling = Noise(uv * 0.046);
                half paint = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv * 0.87).g;
                float band = abs(frac((uv.x - uv.y * 0.48) * 1.75 + 0.1) - 0.5);
                half stripe = (1 - smoothstep(0.088,0.103,band)) * smoothstep(0.11,0.17,uv.y)
                    * (1 - smoothstep(0.58,0.63,uv.y));
                half3 base = lerp(half3(0.93,0.74,0.50),half3(0.96,0.226,0.026),stripe);
                float rim = 1 - smoothstep(0.012,0.086,abs(uv.y - 0.714));
                float grime = 1 - smoothstep(-0.07,0.24,uv.y);
                half rust = smoothstep(0.45,0.57, mottling + speck * 0.41 + rim * 0.48 + grime * 0.33);
                return lerp(base * (0.91 + paint * 0.13 + speck * 0.08 - grime * 0.38),
                    half3(0.27,0.081,0.024) * (1 + speck * 0.54),rust);
            }

            half4 Frag(Output i) : SV_Target
            {
                float3 p = i.world;
                half3 n = normalize(i.normal);
                half3 pigment = i.color.rgb;
                // Mipmaps remove fine speckles before they shimmer on the horizon.
                float2 plane = p.xz + p.y * float2(0.39, 0.76);
                half flecks = Noise(plane * 0.16);
                half mottle = Noise(plane * 0.009);
                half canopy = 0;
                half mode = _LandscapeSurface.x;
                bool island = mode != 1 && _LandscapeSurface.w > .5;
                if (mode == 1)
                {
                    canopy = SAMPLE_TEXTURE2D(_Canopy, sampler_Canopy, (p.xz + float2(512,64)) / 1024.0).r;
                    float2 along = float2(i.mask.x, p.z);
                    half grit = Noise(along * float2(0.061, 0.018));
                    float edge = abs(along.x) - i.mask.y;
                    float track = (abs(along.x + mottle * 0.22) - 1.32) * 2.35;
                    half rut = exp2(-track * track);
                    half verge = smoothstep(-0.48, 0.92, edge + mottle * 1.19 + grit * 0.55 + flecks * 0.36);
                    half2 marks = SAMPLE_TEXTURE2D(_Grain, sampler_Grain,
                        plane * float2(0.17,0.135) + mottle * 0.015).gb - 0.502;
                    half3 dust = half3(0.362,0.213,0.144) * (1 + grit * 0.26 + flecks * 0.22 + mottle * 0.145);
                    // Broken longitudinal brush marks follow the road across bends.
                    half streak = Noise(along * float2(.029,.0028));
                    half worn = smoothstep(.24,.41,abs(track)) * (1 - smoothstep(.44,.88,abs(track)));
                    dust *= 1 + worn * (.14 + streak * .21) + mottle * half3(.13,.08,.02);
                    dust *= 1 + streak * (.10 + rut * .22);
                    dust *= 1 - rut * (0.29 + grit * 0.18) - smoothstep(-1.1,0.3,edge) * 0.12;
                    dust *= 1 + marks.y * (0.25 + 0.82 * smoothstep(-2.2,-0.25,edge));
                    // Local shore follows the water mesh even where its edge
                    // crosses sand on the same elevation as the inland meadow.
                    float2 lakeUV = (p.xz - _LandscapeSurface.yz) * _BaseMap_ST.xy;
                    float bank = (length(lakeUV) - 1) * 90 + max(0, p.y - _LandscapeSurface.w) * 1.8;
                    float shore = bank + mottle * 2.8 + grit * 0.47;
                    half3 sand = lerp(half3(.32,.226,.148),half3(.56,.378,.186),smoothstep(-4.2,1.2,shore));
                    half patchTone = Noise(p.xz * .000235 + .27);
                    half field = Noise(p.xz * .000069 + patchTone * .002);
                    half dry = smoothstep(-.27,.35,field + patchTone * .46);
                    half3 fieldTint = lerp(half3(.48,.69,.65),half3(1.23,1.01,.87),dry);
                    pigment *= lerp(1,fieldTint,smoothstep(1,14,edge));
                    // Mixed dry stems and olive undergrowth soften the verge.
                    half dryBand = 1 - smoothstep(1.1,9,edge + patchTone * 5);
                    pigment *= lerp(1, half3(1.09,.901,.80), dryBand);
                    pigment *= 1 + patchTone * half3(.44,.27,.12);
                    pigment = lerp(sand, pigment, smoothstep(2.4,8.5,shore + patchTone * 7));
                    pigment = lerp(dust, pigment * (1 + mottle * 0.32 + flecks * 0.23 + marks.x * 0.56), verge);
                }
                else if (mode == 6)
                {
                    half3 atlas = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.mask).rgb;
                    half leaf = smoothstep(.0,.055,atlas.g - atlas.r);
                    half3 needles = lerp(half3(.062,.093,.04),half3(.165,.191,.064),
                        saturate(.24 + atlas.g + Noise(p.xz * .00018)));
                    pigment = lerp(half3(.113,.053,.025),needles,leaf);
                }
                else if (mode == 3)
                {
                    half grove = Noise(p.xz * .00018);
                    pigment *= lerp(half3(.28,.365,.255),half3(.60,.54,.225),saturate(.48 + grove * 1.6));
                }
                else if (mode == 4)
                {
                    float2 rockUV = float2(p.z + p.x * .54 - p.y * .28, p.y + p.z * .37 - p.x * .28);
                    rockUV += float2(.57,.92) * Noise(rockUV * .0011);
                    float2 cut = float2(rockUV.x + rockUV.y * .62, rockUV.y - rockUV.x * .48);
                    half slab = FaceTone(cut * float2(.043,.018));
                    half joint = FaceTone(rockUV * float2(.015,.060) + .43);
                    half fissure = smoothstep(.19,.36,-joint) * smoothstep(.03,.31,slab);
                    half shade = 1 + slab * .74 + joint * .29 + mottle * .12 + flecks * .07 - fissure * .44;
                    pigment *= half3(.55,.535,.575) * shade;
                    half moss = smoothstep(.24,.41,joint + mottle * .24) * smoothstep(.09,.31,slab);
                    pigment = lerp(pigment,half3(.264,.21,.057),moss * .68);
                }
                else if (mode == 5) pigment = PaintedMetal(i.mask);
                else if (i.mask.y > 0.5)
                {
                    // The same slope mask leaves snow on shelves and bare rock on steep faces.
                    float elevation = i.mask.x;
                    half slope = saturate(n.y);
                    // Vertical ribs split the large faces, with long grassy benches
                    // crossing them. The slope still determines where snow can settle.
                    float2 strata = float2(p.x + p.z * .49 - p.y * .37, p.y + p.x * .21);
                    // Break long rectangular bands into irregular, connected ledges.
                    half fold = Noise(strata * .000128);
                    strata += float2(17,28) * fold;
                    half rib = FaceTone(float2(strata.x + strata.y * .21, strata.y - strata.x * .45) * float2(.014,.0039));
                    half shelf = FaceTone(strata * float2(.0026,.0108) + .32);
                    half stratum = rib * .57 + shelf * .72 + .12 * mottle;
                    half3 rock = half3(0.25,0.224,0.224);
                    if (i.mask.y > 1.5)
                    {
                        half snow = smoothstep(0.78,0.82,elevation + slope * 0.26 + stratum * 0.18);
                        pigment = lerp(half3(0.135,0.225,0.39),half3(1.26,1.32,1.45),snow);
                    }
                    else
                    {
                        half grass = smoothstep(0.46,0.54,slope + shelf * 0.34 + rib * 0.095 - max(0,elevation - 0.75));
                        half3 moss = lerp(half3(0.122,0.184,0.054),half3(0.67,0.49,0.104),
                            saturate(elevation * 1.25 + shelf * .36));
                        pigment = lerp(rock,moss,grass);
                    }
                    pigment *= 1 + rib * .71 + shelf * .10;
                }
                else pigment *= 1 + mottle * 0.13 + flecks * 0.10;

                Light sun = GetMainLight(TransformWorldToShadowCoord(p));
                half shadow = lerp(sun.shadowAttenuation, 1, GetMainLightShadowFade(p));
                shadow = min(shadow, 1 - canopy * 0.74);
                half diffuse = saturate(dot(n, sun.direction) * 0.92 + 0.08);
                half daylight = smoothstep(.035,.44,sun.color.r) * (island ? 1 - _JR_AtmoNight.x : 1);
                half3 sky = AlpineFill(n, daylight);
                if (!island && (mode == 1 || mode == 4 || (mode == 0 && i.mask.y > .5 && i.mask.y < 1.5)))
                {
                    sky *= 1 - i.relief.x * .43;
                    shadow = min(shadow, 1 - i.relief.y * .79);
                    pigment *= 1 - i.relief.x * half3(.24,.18,.09);
                }
                if (mode == 5) sky = half3(0.385,0.375,0.405);
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(i.clipPos));
                    sky *= ao.indirectAmbientOcclusion;
                    diffuse *= ao.directAmbientOcclusion;
                #endif
                // Broad pools of shade across the valley, stable in world space.
                float distanceXZ = length(p.xz - GetCameraPositionWS().xz);
                half cover = Noise(p.xz * 0.000041 + 0.176) + Noise(p.xz * 0.000086) * 0.28;
                half cloud = smoothstep(-0.18,0.24,cover) * smoothstep(45,145,distanceXZ);
                diffuse *= 1 - cloud * 0.37 * (1 - smoothstep(110,235,p.y));
                half3 key = sun.color * (diffuse * shadow * 0.85);
                if (mode != 5)
                {
                    key *= lerp(1,half3(1.11,1.02,.93),daylight);
                    sky *= half3(.89,.92,1.035);
                }
                half3 lit = pigment * (sky + key);
                if (island) return half4(lit,1); // Island camera applies its own weather haze.
                return half4(AlpineAir(lit, p - GetCameraPositionWS(), sun.direction, daylight), 1);
            }
            ENDHLSL
        }
        UsePass "JunkRace/Toon/ShadowCaster"
        UsePass "JunkRace/Toon/DepthOnly"
        UsePass "JunkRace/Toon/DepthNormals"
    }
    Dependency "Lake" = "JunkRace/Visual Overhaul/Alpine Lake"
}
