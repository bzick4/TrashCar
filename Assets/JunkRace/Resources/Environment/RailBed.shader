Shader "JunkRace/Rail Bed"
{
    Properties
    {
        _Bed ("Щебень", Vector) = (0.49, 0.445, 0.38, 1)
        _Board ("Доски", Vector) = (0.48, 0.37, 0.27, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-70" "RenderType"="Transparent" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            float4 _Bed;
            float4 _Board;

            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 world : TEXCOORD0; float2 uv : TEXCOORD1; half4 color : COLOR; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.world = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.world);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            float Hash(float2 cell)
            {
                float3 p = frac(float3(cell.xyx) * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 gravel = input.world.xz * 10.0;
                gravel.x += floor(gravel.y) * 0.47;
                half stone = Hash(floor(gravel));
                half visibility = 1.0 - smoothstep(0.035, 0.12, length(fwidth(input.world.xz)));
                half3 bed = SRGBToLinear(_Bed.rgb);
                bed *= lerp(1.0, 0.67 + stone * 0.72, visibility);

                half seams = smoothstep(0.02, 0.10, frac(input.uv.x * 2.4));
                seams = lerp(0.88, seams, visibility);
                half plank = Hash(float2(floor(input.uv.x * 2.4), floor(input.uv.y * 0.6)));
                half3 boards = SRGBToLinear(_Board.rgb) * (0.65 + plank * 0.3 + seams * 0.21);
                half3 albedo = lerp(bed, boards, input.color.r);

                Light sun = GetMainLight(TransformWorldToShadowCoord(input.world));
                half shadow = lerp(0.46, 0.90, sun.shadowAttenuation);
                half3 color = albedo * (sun.color * shadow + SampleSH(half3(0, 1, 0)) * 0.6);
                return half4(color, input.color.a);
            }
            ENDHLSL
        }
    }
}
