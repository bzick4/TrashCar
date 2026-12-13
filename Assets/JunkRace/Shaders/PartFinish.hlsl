#ifndef JR_PART_FINISH
#define JR_PART_FINISH
TEXTURE2D(_PartGrain);
SAMPLER(sampler_PartGrain);

// Object coordinates keep scratches fixed when a part is carried or a tire spins.
half3 PartPigment(float3 p, half3 baseColor)
{
    float3 q = (p - _PartCenter.xyz) * _PartScale.xyz;
    q = _PartCenter.w < .5 ? q.yxz : (_PartCenter.w < 1.5 ? q : q.xzy);
    float3 local = _ObjectFinish < 4.5 ? q : p;
    float2 uv = local.xz + local.y * float2(.38,.83);
    half fleck = SAMPLE_TEXTURE2D(_PartGrain,sampler_PartGrain,uv*.48).r - .5;
    half patchTone = SAMPLE_TEXTURE2D(_PartGrain,sampler_PartGrain,uv*.037).r - .5;
    half3 pigment = baseColor;
    if (_ObjectFinish < 3.5)
    {
        // Wrap the hazard stripes around the outer shell, away from the lip.
        float height = q.y * .5 + .5;
        float side = abs(q.x) + abs(q.z);
        float lane = frac((abs(q.x) - abs(q.z)*1.45 - height*.30) * 2.15 + .22);
        float band = smoothstep(.26,.29,lane) * (1 - smoothstep(.65,.68,lane));
        band *= smoothstep(.18,.205,height) * (1-smoothstep(.76,.79,height)) * smoothstep(.63,.89,side);
        pigment *= lerp(half3(1,1,1),half3(1,.244,.026),band);
        half lip = smoothstep(.895,.98,height);
        half foot = 1 - smoothstep(.02,.36,height);
        half wear = smoothstep(.34,.46,patchTone + fleck*.37 + lip*.22 + foot*.19);
        pigment = lerp(pigment * (1 - foot*.28),half3(.205,.072,.027),wear);
        return pigment * (1 + fleck*.11 + patchTone*.13);
    }
    if (_ObjectFinish < 4.5)
    {
        float radius = length(q.xz);
        half dust = smoothstep(.72,1.03,radius) * saturate(.58 + patchTone*.62 + fleck*.39);
        return pigment * (.72 + .33 * abs(q.y)) + half3(.123,.077,.046) * dust;
    }
    half abrasion = smoothstep(.24,.46,patchTone + fleck*.28);
    if (_ObjectFinish < 5.5) pigment = lerp(pigment * half3(.84,.83,.82),half3(.19,.079,.031),abrasion*.74);
    else if (_ObjectFinish < 6.5) pigment *= .87 + .36*patchTone;
    else if (_ObjectFinish < 7.5) pigment = lerp(pigment*.72,half3(.19,.104,.062),abrasion*.68);
    else if (_ObjectFinish > 8.5) pigment *= .80 + fleck*.28;
    return pigment * (1 + fleck*.21 + patchTone*.24);
}
#endif
