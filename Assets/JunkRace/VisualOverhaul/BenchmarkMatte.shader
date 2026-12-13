Shader "JunkRace/Visual Overhaul/Matte Landscape"
{
    Properties
    {
        [HideInInspector] _BaseMap ("Base map", 2D) = "white" {}
        [HideInInspector] _BaseColor ("Base color", Color) = (1, 1, 1, 1)
        [HideInInspector] _Cutoff ("Cutoff", Float) = 0
        _Detail ("Fine grain", Range(0, 0.25)) = 0.14
        _Atmosphere ("Atmosphere", Range(0, 1)) = 1
        _Unlit ("Unlit", Range(0, 1)) = 0
        _WorldLighting ("World lighting", Range(0, 1)) = 0
        [HideInInspector] _Verge ("Ground scale, origin and enabled", Vector) = (0,0,0,0)
        [HideInInspector] _GroundTint ("Ground tint", Vector) = (1,1,1,1)
        _Road ("Road", Range(0, 1)) = 0
        _Enamel ("Enamel", Range(0, 1)) = 0
        _DetailMap ("Enamel wear", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Cull Off
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "../Shaders/AtmosphereCommon.hlsl"
            #include "AlpineLight.hlsl"
            #include "IslandGround.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_DetailMap);
            SAMPLER(sampler_DetailMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _Verge;
                half4 _GroundTint;
                float _Road;
                float _WorldLighting;
                float _Detail;
                float _Atmosphere;
                float _Unlit;
                float _Enamel;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 color : COLOR;
                float3 positionOS : TEXCOORD2;
                half3 normalOS : TEXCOORD3;
                float across : TEXCOORD4;
                float along : TEXCOORD5;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = v.color;
                o.across = _Verge.w > 0.5 ? 1 + v.uv.x : v.uv.x * 2 - 1;
                o.along = v.uv.y * 9;
                o.positionOS = v.positionOS.xyz;
                o.normalOS = v.normalOS;
                return o;
            }

            float Hash(float2 p)
            {
                return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
            }

            float Grain(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1,0)), u.x),
                    lerp(Hash(i + float2(0,1)), Hash(i + 1), u.x), u.y) - 0.5;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                VertexPositionInputs p = (VertexPositionInputs)0;
                p.positionCS = TransformWorldToHClip(i.positionWS);
                p.positionWS = i.positionWS;
                Light sun = GetMainLight(GetShadowCoord(p));
                half diffuse = saturate(dot(normalize(i.normalWS), sun.direction));
                half3 ambient = half3(0.35, 0.42, 0.55);
                half3 direct = sun.color * (diffuse * sun.shadowAttenuation * 0.74);
                float grain = Grain(i.positionWS.xz * float2(5.5, 2.9)) + 0.41 * Grain(i.positionWS.xz * 0.51);
                grain *= abs(i.normalWS.y) * (1 - smoothstep(45, 145, distance(i.positionWS, GetCameraPositionWS())));
                half3 albedo = i.color.rgb * (1 + grain * _Detail);
                if (_Road > 0.5)
                {
                    // World-space grain stays continuous where separate road sections meet.
                    float shade = Grain(i.positionWS.xz * 0.12);
                    float edge = abs(i.across);
                    float track = (edge - 0.38 + shade * 0.085) * 8.0;
                    float dist = distance(i.positionWS, GetCameraPositionWS());
                    float rut = exp(-track * track) * (1 - smoothstep(55, 150, dist));
                    float shoulder = smoothstep(0.62, 1.0, edge + grain * 0.13);
                    albedo = _BaseColor.rgb * (1 + grain * (_Detail + shoulder * 0.20) + shade * 0.28)
                        * (1 - rut * (0.18 + grain * 0.09) - shoulder * 0.10);
                    if (_JR_IslandUV.x > 0)
                    {
                        half streak = SAMPLE_TEXTURE2D(_JR_IslandGrain, sampler_JR_IslandGrain,
                            float2(i.across * .14, i.along * .0028)).r - .5;
                        half chips = SAMPLE_TEXTURE2D(_JR_IslandGrain, sampler_JR_IslandGrain,
                            i.positionWS.xz * float2(.17,.135)).b - .502;
                        albedo *= 1 + streak * (.10 + rut * .22) - rut * .11 + chips * (.25 + shoulder * .82);
                    }
                    // Ground-locked chips fade before their footprint drops below a pixel.
                    if (dist < 48)
                    {
                        float2 cell = i.positionWS.xz * 3.3;
                        float id = Hash(floor(cell));
                        float2 delta = frac(cell) - 0.3 - 0.4 * frac(id * float2(7, 31));
                        delta.y *= 1.45;
                        float chip = (1 - smoothstep(0.08, 0.19, length(delta))) *
                            step(0.94 - shoulder * 0.32, id) * (1 - smoothstep(14, 48, dist));
                        albedo *= 1 + chip * (frac(id * 19) - 0.56) * 1.05;
                    }
                    if (_Verge.w > 0.5)
                    {
                        float2 uv = (i.positionWS.xz + _Verge.z) * _Verge.xy;
                        half3 ground = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb * _GroundTint.rgb;
                        float dust = 1.65 + shade * 1.6 + Grain(i.positionWS.xz * 0.81) * 0.84;
                        float blend = smoothstep(0, max(0.48, dust), (edge - 1) * (1 + grain * 0.72));
                        if (_JR_IslandUV.x > 0)
                        {
                            // Match warm dry grass to the soil and cool down the outer edge.
                            half grass = smoothstep(.02,.13,ground.g - ground.b);
                            ground *= lerp(1,half3(.76,.75,.90),grass);
                            ground *= lerp(1,half3(1.42,1.04,.74),grass * (1 - smoothstep(1,7,edge)));
                        }
                        albedo = lerp(albedo, ground * (1 + grain * 0.16), blend);
                    }
                }
                if (_Enamel > 0.5)
                {
                    float3 coords = i.positionOS * 1.45;
                    half3 weights = pow(abs(normalize(i.normalOS)), 4.0);
                    weights /= max(weights.x + weights.y + weights.z, 0.001);
                    half3 wear =
                        SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, coords.zy).rgb * weights.x +
                        SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, coords.xz).rgb * weights.y +
                        SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, coords.xy).rgb * weights.z;
                    half paint = smoothstep(0.05, 0.41, wear.g);
                    float bands = abs(frac((coords.x + coords.z * 0.61 + coords.y * 0.16) * 0.89) - 0.5);
                    half stripe = (1.0 - smoothstep(0.079, 0.087, bands)) * (1.0 - smoothstep(0.41, 0.77, weights.y));
                    half3 ceramic = lerp(half3(0.84, 0.72, 0.55), half3(0.75, 0.29, 0.075), stripe);
                    albedo = lerp(half3(0.28, 0.105, 0.036), ceramic, paint);
                }
                // Only free-world landscape materials opt into the alpine palette.
                half daylight = _WorldLighting * (1 - saturate(_JR_AtmoNight.x));
                ambient = lerp(ambient, half3(0.23, 0.32, 0.52), daylight);
                direct *= lerp(half3(1, 1, 1), half3(1.28, 1.11, 0.91), daylight);
                ambient *= lerp(1.0, 0.20, _JR_AtmoNight.x * max(_Road, _WorldLighting));
                if (_Road > .5 && _JR_IslandUV.x > 0)
                {
                    half day = 1 - _JR_AtmoNight.x;
                    ambient = AlpineFill(normalize(i.normalWS), day);
                    direct *= half3(1.27,1.17,1.07);
                    albedo *= IslandGroundLight(i.positionWS,sun.direction);
                }
                half3 shaded = albedo * lerp(ambient + direct, 1, _Unlit);
                if (_Road > .5 && _JR_IslandUV.x > 0) return half4(shaded,1);
                return half4(lerp(shaded, JR_ApplyAtmosphere(shaded, i.positionWS), _Atmosphere), 1);
            }
            ENDHLSL
        }
        UsePass "JunkRace/Toon/ShadowCaster"
    }
    Fallback Off
}
