Shader "JunkRace/Visual Overhaul/Alpine Lake"
{
    Properties
    {
        _Grain ("Ripple noise", 2D) = "gray" {}
        _Basin ("Center XZ and inverse radii", Vector) = (0,0,1,1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "AlpineLight.hlsl"
            #include "../Shaders/AtmosphereCommon.hlsl"
            TEXTURE2D(_Grain);
            SAMPLER(sampler_Grain);
            CBUFFER_START(UnityPerMaterial)
                float4 _Basin;
            CBUFFER_END

            struct Varyings { float4 clipPos : SV_POSITION; float3 world : TEXCOORD0; float bank : TEXCOORD1; };
            Varyings Vert(float4 vertex : POSITION, float2 uv : TEXCOORD0)
            {
                Varyings o;
                o.bank = uv.x;
                o.world = TransformObjectToWorld(vertex.xyz);
                o.clipPos = TransformWorldToHClip(o.world);
                return o;
            }

            half Grain(float2 uv)
            {
                return SAMPLE_TEXTURE2D(_Grain, sampler_Grain, uv).r - .5;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 screen = GetNormalizedScreenSpaceUV(i.clipPos);
                float raw = SampleSceneDepth(screen);
                #if !UNITY_REVERSED_Z
                    raw = lerp(UNITY_NEAR_CLIP_VALUE, 1, raw);
                #endif
                float3 bed = ComputeWorldSpacePosition(screen, raw, UNITY_MATRIX_I_VP);
                float2 p = i.world.xz;
                // Fade the open boundary as well as actual terrain intersections.
                float radius = length((p - _Basin.xy) * _Basin.zw);
                half patchiness = Grain(p * .00021);
                bool island = _Basin.z == 0;
                float margin = island ? i.bank : (1 - radius) / max(.0001,max(_Basin.z, _Basin.w));
                margin -= max(0, 2.6 + patchiness * 6 + Grain(p * .0016) * 1.45);
                float depth = min(margin * .53, i.world.y - bed.y);
                half transparency = smoothstep(0, .66, depth);
                half deep = smoothstep(.16, 3.7, depth + patchiness * .45);
                half3 lake = lerp(half3(.133,.31,.315),half3(.054,.148,.295),deep);
                float t = _Time.y * .0013;
                float2 waves = p * float2(.0016,.013);
                half swell = Grain(waves + float2(t, -t)) + .55 * Grain(waves * 1.82 + t);
                float3 ray = i.world - GetCameraPositionWS();
                half grazing = 1 - saturate(-normalize(ray).y * 2.2 + swell * .17);
                lake = lerp(lake, half3(.144,.245,.39), grazing * grazing * .55);
                lake *= 1 + patchiness * .21 + swell * .12;
                lake += smoothstep(.35,.56,swell) * half3(.047,.066,.085);
                Light sun = GetMainLight();
                half day = smoothstep(.035,.44,sun.color.r);
                if (island) day *= 1 - _JR_AtmoNight.x;
                lake *= lerp(.12,1,day);
                if (island) lake = lerp(lake, _JR_AtmoFar.rgb, .27 * _JR_AtmoNight.y);
                return half4(island ? JR_ApplyAtmosphere(lake,i.world) : AlpineAir(lake, ray, sun.direction, day), transparency * lerp(.61,.99,deep));
            }
            ENDHLSL
        }
    }
}
