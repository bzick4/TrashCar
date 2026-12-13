// Each channel stores the steepest slope towards +X, -X, +Z or -Z.
// Direction is evaluated against the current sun or moon, never baked in.
TEXTURE2D(_JR_IslandHorizons);
SAMPLER(sampler_JR_IslandHorizons);
TEXTURE2D(_JR_IslandGrain);
SAMPLER(sampler_JR_IslandGrain);
float4 _JR_IslandUV;

half3 IslandGroundLight(float3 p, half3 sun)
{
    if (_JR_IslandUV.x <= 0) return 1;
    float2 uv = p.xz * _JR_IslandUV.x + .5;
    half4 slopes = SAMPLE_TEXTURE2D(_JR_IslandHorizons, sampler_JR_IslandHorizons, uv);
    half2 toward = lerp(slopes.yw, slopes.xz, step(0.0, sun.xz));
    half obstruction = dot(toward, abs(sun.xz)) * 2;
    half shade = smoothstep(-.06,.23,obstruction - max(.12,sun.y));
    half basin = saturate(max(slopes.x + slopes.y, slopes.z + slopes.w));
    half4 grain = SAMPLE_TEXTURE2D(_JR_IslandGrain,sampler_JR_IslandGrain,p.xz * .135);
    half cloud = SAMPLE_TEXTURE2D(_JR_IslandGrain,sampler_JR_IslandGrain,p.xz * .000041 + .176).r;
    half fleck = (grain.r - .5) * .21 + (grain.g - .502) * .47;
    half cover = smoothstep(.31,.78,cloud) * .22;
    return (1 + fleck) * (1 - half3(.39,.34,.26) * shade)
        * (1 - half3(.24,.19,.12) * basin) * (1 - half3(1,.86,.60) * cover);
}
