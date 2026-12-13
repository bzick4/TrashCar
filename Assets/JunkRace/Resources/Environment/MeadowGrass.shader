Shader "JunkRace/Meadow Grass"
{
    Properties
    {
        [MainTexture] _BaseMap("Grass tuft", 2D) = "white" {}
        _GrassFadeRange("Fade start/end", Vector) = (110,155,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _GrassFadeRange;
            CBUFFER_END
            float4 _GrassVehicles[4];
            float4 _JR_IslandUV;
            float4 _JR_AtmoNight;
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; half4 tint : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 tint : COLOR; float2 fadeFog : TEXCOORD1; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 p = TransformObjectToWorld(input.positionOS.xyz);
                float2 bend = 0;
                [unroll] for (int i = 0; i < 4; i++)
                {
                    float3 d = p - _GrassVehicles[i].xyz;
                    float distance = length(d.xz);
                    float weight = (1 - smoothstep(0.35, 3.3, distance)) *
                        (1 - smoothstep(1.5, 3.0, abs(d.y))) * _GrassVehicles[i].w;
                    bend += d.xz / max(0.35, distance) * weight;
                }
                p.xz += bend * (0.29 * input.uv.y * input.uv.y);
                output.positionCS = TransformWorldToHClip(p);
                output.fadeFog = float2(smoothstep(_GrassFadeRange.x, _GrassFadeRange.y, length(p.xz - GetCameraPositionWS().xz)), ComputeFogFactor(output.positionCS.z));
                output.uv = input.uv;
                output.tint = input.tint;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float variant = round(input.tint.a * 3.0);
                float2 tile = float2(fmod(variant, 2.0), floor(variant * 0.5));
                // The 512 atlas has four 256px tiles, each with four transparent padding pixels.
                float2 atlasUv = tile * 0.5 + (4.5 + input.uv * 247.0) / 512.0;
                half4 tuft = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, atlasUv);
                clip(tuft.a - lerp(0.43, 1.01, input.fadeFog.x));
                Light sun = GetMainLight();
                half3 light = max(half3(0.12, 0.14, 0.17), SampleSH(half3(0, 1, 0)));
                light += sun.color * saturate(sun.direction.y) * half3(0.52, 0.45, 0.30);
                // Keep the atlas silhouette and vehicle bend. The verge takes the
                // benchmark grass palette while shaded parts retain the blade texture.
                half3 gold = lerp(half3(0.64, 0.46, 0.13), half3(0.94, 0.61, 0.17), input.uv.y);
                half3 blade = lerp(tuft.rgb, gold * (0.42 + tuft.g), input.tint.g);
                if (_JR_IslandUV.x > 0)
                {
                    half3 olive = half3(.24,.274,.075) * (.48 + tuft.g);
                    blade = lerp(olive, gold * (.42 + tuft.g),input.tint.g);
                    light *= lerp(1,.4,_JR_AtmoNight.x);
                }
                return half4(MixFog(blade * input.tint.r * lerp(0.74, 1.1, input.uv.y) * light, input.fadeFog.y), 1);
            }
            ENDHLSL
        }
    }
}
