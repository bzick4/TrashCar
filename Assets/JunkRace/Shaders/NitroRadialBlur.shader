// Радиальное размытие от центра экрана — «скорость» как в GTA при разгоне.
// Сила = _Strength (0 — пиксель в пиксель, без изменений).
// Подключается Full Screen Pass в рендерере URP; силу крутит FollowCamera при нитро.
Shader "Hidden/JunkRace/NitroRadialBlur"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off
        ZTest Always
        Cull Off
        Blend Off

        Pass
        {
            Name "NitroRadialBlur"

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            // 0 — без эффекта; ~0.05 — мягкий GTA-шный шлейф; 0.12+ — сильный буст.
            float _Strength;

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;

                if (_Strength <= 0.001)
                    return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);

                // Классика: несколько сэмплов к центру, сильнее у краёв (длина вектора от центра).
                const int Samples = 8;
                float2 center = float2(0.5, 0.5);
                float2 toCenter = center - uv;
                // Квадрат расстояния: середина почти не смазывается, края — сильнее (как в GTA).
                float edge = saturate(dot(uv - center, uv - center) * 4.0);
                float strength = _Strength * (0.35 + 0.65 * edge);

                float3 acc = 0;
                [unroll]
                for (int i = 0; i < Samples; i++)
                {
                    float t = (float)i / (Samples - 1);
                    float2 sampleUV = uv + toCenter * strength * t;
                    acc += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, sampleUV).rgb;
                }
                half4 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                color.rgb = acc / Samples;
                return color;
            }
            ENDHLSL
        }
    }
}
