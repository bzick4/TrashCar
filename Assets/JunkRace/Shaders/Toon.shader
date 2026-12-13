// Стилизованный «мультяшный» свет для JunkRace.
// Мягкая граница света и тени, цветные (холодные) тени, ободок по краю, маленький блик
// и лёгкие «мазки» шума в мировых координатах, чтобы плоские коробки не выглядели пластиком.
Shader "JunkRace/Toon"
{
    Properties
    {
        [MainColor] _BaseColor("Цвет", Color) = (1, 1, 1, 1)
        [MainTexture] _BaseMap("Текстура", 2D) = "white" {}

        [Header(Light and shadow)]
        _ShadowColor("Оттенок тени", Color) = (0.42, 0.45, 0.65, 1)
        _RampOffset("Граница света", Range(-1, 1)) = 0.0
        _RampSoftness("Мягкость границы", Range(0.01, 1)) = 0.12
        _AmbientStrength("Свет неба", Range(0, 2)) = 0.6

        [Header(Rim)]
        _RimColor("Цвет ободка", Color) = (1, 0.95, 0.85, 1)
        _RimStrength("Сила ободка", Range(0, 1)) = 0.2
        _RimPower("Ширина ободка", Range(1, 10)) = 4

        [Header(Highlight)]
        _SpecStrength("Сила блика", Range(0, 1)) = 0.15
        _SpecSize("Размер блика", Range(0, 0.2)) = 0.03

        [Header(Paint noise)]
        _NoiseScale("Масштаб пятен", Float) = 1.2
        _NoiseStrength("Сила пятен", Range(0, 0.5)) = 0.1

        [HideInInspector] _PartGrain("Part grain", 2D) = "gray" {}
        [HideInInspector] _PartCenter("Part center", Vector) = (0,0,0,0)
        [HideInInspector] _PartFinish("Part finish", Float) = 0
        [HideInInspector] _PartScale("Part scale", Vector) = (1,1,1,0)
        [HideInInspector] _ObjectFinish("Object finish", Float) = 0
        [HideInInspector] _LandscapeSurface("Landscape surface", Vector) = (0, 0, 0, 0)
        [HideInInspector] _Cutoff("Alpha Cutoff", Range(0, 1)) = 0.5
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #pragma multi_compile_instancing

            #include "ToonInput.hlsl"
            #include "PartFinish.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            half _JRLandscapeLook;
            float4 _JRForestBendView;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3  normalWS   : TEXCOORD2;
                half   fogFactor  : TEXCOORD3;
                float3 positionOS : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs nrm = GetVertexNormalInputs(input.normalOS);
                o.positionCS = pos.positionCS;
                o.positionWS = pos.positionWS;
                o.positionOS = input.positionOS.xyz;
                o.normalWS = nrm.normalWS;
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                o.fogFactor = ComputeFogFactor(pos.positionCS.z);
                return o;
            }

            // Дешёвый value-noise: даёт «неровную покраску» без текстур.
            float JR_Hash(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float JR_Noise(float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(
                    lerp(lerp(JR_Hash(i + float3(0, 0, 0)), JR_Hash(i + float3(1, 0, 0)), f.x),
                         lerp(JR_Hash(i + float3(0, 1, 0)), JR_Hash(i + float3(1, 1, 0)), f.x), f.y),
                    lerp(lerp(JR_Hash(i + float3(0, 0, 1)), JR_Hash(i + float3(1, 0, 1)), f.x),
                         lerp(JR_Hash(i + float3(0, 1, 1)), JR_Hash(i + float3(1, 1, 1)), f.x), f.y),
                    f.z);
            }

            half Ramp(half x)
            {
                return smoothstep(_RampOffset - _RampSoftness, _RampOffset + _RampSoftness, x);
            }

            // Насколько точка освещена источником: мягкая ступенька по N·L, умноженная на тень.
            half LitAmount(Light light, half3 n)
            {
                half shadow = smoothstep(0.2, 0.8, light.shadowAttenuation);
                return Ramp(dot(n, light.direction)) * shadow;
            }

            half3 AdditionalLight(Light light, half3 albedo, half3 n)
            {
                return albedo * light.color * light.distanceAttenuation * LitAmount(light, n);
            }

            void LandscapePalette(half biome, half patches, out half3 ground, out half3 dirt)
            {
                half3 groundDark = half3(0.37, 0.45, 0.27);
                half3 groundLight = half3(0.54, 0.53, 0.34);
                half3 dirtDark = half3(0.54, 0.39, 0.26);
                half3 dirtLight = half3(0.68, 0.54, 0.37);
                if (biome == 1)
                {
                    groundDark = half3(0.40, 0.41, 0.33);
                    groundLight = half3(0.55, 0.54, 0.47);
                    dirtDark = half3(0.46, 0.39, 0.33);
                    dirtLight = half3(0.61, 0.53, 0.43);
                }
                else if (biome == 2)
                {
                    groundDark = half3(0.70, 0.78, 0.84);
                    groundLight = half3(0.85, 0.89, 0.90);
                    dirtDark = half3(0.54, 0.60, 0.66);
                    dirtLight = half3(0.71, 0.75, 0.77);
                }
                else if (biome == 3)
                {
                    groundDark = half3(0.64, 0.49, 0.32);
                    groundLight = half3(0.78, 0.65, 0.46);
                    dirtDark = half3(0.58, 0.40, 0.28);
                    dirtLight = half3(0.72, 0.54, 0.36);
                }
                ground = lerp(SRGBToLinear(groundDark), SRGBToLinear(groundLight), smoothstep(0.36, 0.77, patches));
                dirt = lerp(SRGBToLinear(dirtDark), SRGBToLinear(dirtLight), patches);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 albedo = tex.rgb * _BaseColor.rgb;

                half landscape = saturate(_JRLandscapeLook);
                half surfaceType = _LandscapeSurface.x;
                // Фактура движущихся деталей закреплена на модели.
                float3 np = (landscape > 0.0 && surfaceType < 0.5 ? input.positionOS : input.positionWS) * _NoiseScale;
                half noise = JR_Noise(np) * 0.65 + JR_Noise(np * 2.7 + 13.1) * 0.35;
                albedo *= 1.0 + (noise - 0.5) * 2.0 * _NoiseStrength;

                if (_PartFinish > 0.5)
                    albedo = PartPigment(input.positionOS, input.normalWS, tex.rgb * _BaseColor.rgb);
                else if (surfaceType < 0.5 && landscape > 0.0)
                {
                    half lightness = dot(albedo, half3(0.2126, 0.7152, 0.0722));
                    half3 neutral = lightness * half3(1.06, 1.01, 0.91);
                    // Яркие красно-оранжевые метки сохраняют контраст с окружением.
                    half accent = smoothstep(0.28, 0.72, albedo.r - max(albedo.g, albedo.b));
                    half desaturation = _ObjectFinish < 0.5 ? lerp(0.27, 0.11, accent) :
                                        _ObjectFinish < 1.5 ? 0.16 : 0.31;
                    half wear = _ObjectFinish < 0.5 ? 0.19 : _ObjectFinish < 1.5 ? 0.035 : 0.135;
                    half3 matte = lerp(albedo, neutral, desaturation);
                    matte *= 1.0 - smoothstep(0.36, 0.92, lightness) * 0.17;
                    matte *= 1.0 + (noise - 0.5) * wear;
                    if (_ObjectFinish > 2.5 && _ObjectFinish < 3.5)
                    {
                        half rust = smoothstep(0.035, 0.36, albedo.r - albedo.b);
                        half3 zinc = SRGBToLinear(half3(0.38, 0.40, 0.37));
                        half3 paint = SRGBToLinear(half3(0.55, 0.39, 0.28));
                        matte = lerp(zinc, paint, rust) * (0.76 + lightness * 0.28 + noise * 0.17);
                    }
                    else if (_ObjectFinish > 3.5)
                    {
                        half3 coarse = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, input.uv, 3.2).rgb;
                        half coarseLight = dot(coarse, half3(0.2126, 0.7152, 0.0722));
                        half deep = smoothstep(0.04, 0.58, coarseLight);
                        if (_ObjectFinish < 4.5)
                        {
                            half grain = JR_Noise(input.positionOS * float3(4.0, 0.7, 4.0));
                            half3 wood = lerp(SRGBToLinear(half3(0.33, 0.25, 0.18)),
                                              SRGBToLinear(half3(0.64, 0.51, 0.34)), deep);
                            matte = lerp(wood, coarse, 0.18) * (0.88 + grain * 0.20);
                        }
                        else
                        {
                            half3 concrete = lerp(SRGBToLinear(half3(0.38, 0.38, 0.35)),
                                                   SRGBToLinear(half3(0.62, 0.60, 0.53)), deep);
                            matte = lerp(concrete, coarse, 0.15) * (0.94 + noise * 0.12);
                        }
                    }
                    albedo = lerp(albedo, matte, landscape);
                }
                else if (surfaceType > 0.5 && landscape > 0.0)
                {
                    float3 world = input.positionWS;
                    half biome = _LandscapeSurface.y;
                    half from = _LandscapeSurface.z;
                    half patches = JR_Noise(world * 0.16);
                    half grain = JR_Noise(world * 2.5);
                    half3 surface;
                    if (surfaceType < 3.5)
                    {
                        half3 ground, dirt;
                        LandscapePalette(biome, patches, ground, dirt);
                        if (from != biome)
                        {
                            half3 previousGround, previousDirt;
                            LandscapePalette(from, patches, previousGround, previousDirt);
                            half transition = smoothstep(0.0, 1.0, input.uv.y);
                            ground = lerp(ground, previousGround, transition);
                            dirt = lerp(dirt, previousDirt, transition);
                        }
                        surface = ground;
                        if (surfaceType > 1.5 && surfaceType < 2.5)
                        {
                            half edge = min(input.uv.x, 1.0 - input.uv.x);
                            edge += (JR_Noise(world * 0.8) - 0.5) * 0.065;
                            half shoulder = 1.0 - smoothstep(0.015, 0.155, edge);
                            surface = lerp(dirt, ground, shoulder);
                            surface *= lerp(1.0, 0.88, saturate((0.13 - abs(edge - 0.26)) * 7.5));
                        }
                        else if (surfaceType > 2.5) surface = dirt * 0.76;
                    }
                    else if (surfaceType < 4.5)
                    {
                        half leaf = smoothstep(0.035, 0.13, albedo.g - albedo.r);
                        half3 pine = SRGBToLinear(half3(0.25, 0.38, 0.30));
                        half3 sage = SRGBToLinear(half3(0.43, 0.53, 0.35));
                        if (biome == 2) sage = SRGBToLinear(half3(0.39, 0.52, 0.48));
                        if (biome == 3) sage = SRGBToLinear(half3(0.53, 0.54, 0.34));
                        half3 canopy = lerp(pine, sage, JR_Noise(world * 0.09));
                        surface = lerp(albedo * half3(0.86, 0.79, 0.72), canopy, leaf);
                        grain = 0.5;
                    }
                    else if (surfaceType < 5.5)
                    {
                        surface = lerp(SRGBToLinear(half3(0.42, 0.32, 0.24)),
                                       SRGBToLinear(half3(0.58, 0.47, 0.34)), patches);
                    }
                    else
                    {
                        half lightness = dot(albedo, half3(0.2126, 0.7152, 0.0722));
                        half3 rock = lerp(SRGBToLinear(half3(0.34, 0.33, 0.35)),
                                          SRGBToLinear(half3(0.58, 0.55, 0.50)), lightness);
                        half warm = smoothstep(0.025, 0.35, albedo.r - albedo.b);
                        rock = lerp(rock, rock * half3(1.22, 0.92, 0.72), warm);
                        half snow = biome == 2 ? smoothstep(0.45, 0.76, min(albedo.r, min(albedo.g, albedo.b))) : 0.0;
                        surface = lerp(lerp(albedo, rock, 0.83), albedo, snow);
                    }
                    albedo = lerp(albedo, surface * (0.92 + grain * 0.16), landscape);
                }

                half3 n = normalize(input.normalWS);
                half3 v = GetWorldSpaceNormalizeViewDir(input.positionWS);

                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord, input.positionWS, half4(1, 1, 1, 1));
                half lit = LitAmount(mainLight, n);

                half3 ambient = SampleSH(n) * _AmbientStrength;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(input.positionCS));
                    ambient *= ao.indirectAmbientOcclusion;
                    lit *= ao.directAmbientOcclusion;
                #endif

                // Тень не чёрная, а окрашенная: солнце «подмешивает» оттенок тени.
                half3 shade = lerp(_ShadowColor.rgb, half3(0.46, 0.50, 0.60), landscape);
                half3 key = mainLight.color * lerp(half3(1, 1, 1), half3(1.0, 0.94, 0.84), landscape);
                half3 color = albedo * (key * lerp(shade, half3(1, 1, 1), lit) + ambient);

                // Маленький мультяшный блик.
                half3 h = normalize(mainLight.direction + v);
                half spec = smoothstep(1.0 - _SpecSize - 0.01, 1.0 - _SpecSize + 0.01, dot(n, h)) * lit;
                half objectHighlights = 1.0 - step(0.5, surfaceType);
                color += key * spec * _SpecStrength * lerp(1.0, 0.32, landscape) * objectHighlights;

                // Ободок по силуэту — сильнее на освещённой стороне.
                half rim = pow(1.0 - saturate(dot(n, v)), _RimPower) * _RimStrength * (0.35 + 0.65 * lit);
                color += _RimColor.rgb * rim * key * lerp(1.0, 0.55, landscape) * objectHighlights;

                #if defined(_ADDITIONAL_LIGHTS)
                    InputData inputData = (InputData)0;
                    inputData.positionWS = input.positionWS;
                    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                    uint lightsCount = GetAdditionalLightsCount();
                    #if USE_CLUSTER_LIGHT_LOOP
                        [loop] for (uint dirIndex = 0; dirIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); dirIndex++)
                            color += AdditionalLight(GetAdditionalLight(dirIndex, input.positionWS, half4(1, 1, 1, 1)), albedo, n);
                    #endif
                    LIGHT_LOOP_BEGIN(lightsCount)
                        color += AdditionalLight(GetAdditionalLight(lightIndex, input.positionWS, half4(1, 1, 1, 1)), albedo, n);
                    LIGHT_LOOP_END
                #endif

                if (_JRForestBendView.w > 0.5)
                {
                    half viewpoint = 1.0 - smoothstep(43.0, 78.0, distance(_WorldSpaceCameraPos.xz, _JRForestBendView.xz));
                    half depth = smoothstep(27.0, 145.0, distance(_WorldSpaceCameraPos, input.positionWS));
                    half3 warm = color * half3(1.035, 1.0, 0.95);
                    half luminosity = dot(color, half3(0.2126, 0.7152, 0.0722));
                    half3 distant = lerp(color, luminosity * half3(0.84, 0.96, 1.14), 0.36);
                    color = lerp(color, lerp(warm, distant, depth), viewpoint);
                }

                color = MixFog(color, input.fogFactor);
                return half4(color, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "ToonInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #include "ToonInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_instancing
            #include "ToonInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthNormalsPass.hlsl"
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Simple Lit"
}
