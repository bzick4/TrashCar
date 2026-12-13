#ifndef JR_PART_FINISH
#define JR_PART_FINISH
TEXTURE2D(_PartGrain);
SAMPLER(sampler_PartGrain);

// Object coordinates keep scratches fixed when a part is carried or a tire spins.
half3 PartPigment(float3 p, half3 normalWS, half3 baseColor)
{
    float3 q = (p - _PartCenter.xyz) * _PartScale.xyz;
    q = _PartCenter.w < .5 ? q.yxz : (_PartCenter.w < 1.5 ? q : q.xzy);
    float3 local = _PartFinish < 4.5 ? q : p * _PartScale.xyz;
    float2 uv = local.xz + local.y * float2(.38,.83);
    if (_PartFinish > 19.5 && _PartFinish < 22.5)
        return baseColor * (_PartFinish < 20.5 ? .78 : .88);
    // Stretch the same two grain samples along the boards.
    bool wood = (_PartFinish >= 11.5 && _PartFinish < 13.5) || _PartFinish > 18.5;
    if (wood) uv *= float2(.21,1.6);
    half fleck = SAMPLE_TEXTURE2D(_PartGrain,sampler_PartGrain,uv*.48).r - .5;
    half patchTone = SAMPLE_TEXTURE2D(_PartGrain,sampler_PartGrain,uv*.037).r - .5;
    half3 pigment = baseColor;
    if (_PartFinish < 3.5)
    {
        // Wrap the hazard stripes around the outer shell, away from the lip.
        float height = q.y * .5 + .5;
        float3 n = TransformWorldToObjectNormal(normalWS);
        n = _PartCenter.w < .5 ? n.yxz : (_PartCenter.w < 1.5 ? n : n.xzy);
        half outer = smoothstep(.16,.43,dot(n.xz,q.xz));
        float lane = frac((abs(q.x) - abs(q.z)*1.45 - height*.30) * 1.62 + .22);
        float band = smoothstep(.26,.29,lane) * (1 - smoothstep(.65,.68,lane));
        band *= smoothstep(.32,.34,height) * (1-smoothstep(.76,.79,height)) * outer * smoothstep(.36,.52,abs(q.x));
        pigment *= lerp(half3(1,1,1),half3(.86,.177,.019),band);
        half lip = smoothstep(.895,.98,height);
        half foot = 1 - smoothstep(.02,.36,height);
        half wear = smoothstep(.34,.46,patchTone + fleck*.37 + lip*.19 + foot*.23);
        pigment = lerp(pigment * (1 - foot*.34 - (1 - outer)*.14),half3(.205,.072,.027),wear);
        return pigment * (1 + fleck*.11 + patchTone*.13);
    }
    if (_PartFinish < 4.5)
    {
        float radius = length(q.xz);
        half dust = smoothstep(.72,1.03,radius) * saturate(.58 + patchTone*.62 + fleck*.39);
        return pigment * (.72 + .33 * abs(q.y)) + half3(.074,.051,.035) * dust;
    }
    half abrasion = smoothstep(.24,.46,patchTone + fleck*.28);
    if (wood)
    {
        half grain = .88 + .36*patchTone + .27*fleck;
        half chips = smoothstep(.22,.39,patchTone + fleck*.36);
        half painted = (_PartFinish > 12.5 && _PartFinish < 19.5) ? 1 : 0;
        return lerp(pigment,half3(.32,.158,.068),chips*painted) * grain;
    }
    // Lacquer and vinyl fade without exposing rusty metal.
    if (_PartFinish > 17.5)
        return lerp(pigment,half3(.85,.71,.51),abrasion*.32) * (.92 + patchTone*.14);
    if (_PartFinish > 16.5)
    {
        half nap = saturate(.38 + patchTone + fleck*.32);
        return lerp(pigment*.66, pigment + half3(.092,.045,.022),nap) * (1 + fleck*.22);
    }
    if (_PartFinish > 15.5)
        return lerp(pigment,half3(.24,.103,.047),abrasion) * (.85 + fleck*.39 + patchTone*.32);
    if (_PartFinish > 14.5)
        return pigment * (.88 + .28 * normalWS.y) + half3(.09,.14,.16) * smoothstep(.08,.25,uv.y + uv.x*.45);
    if (_PartFinish > 13.5)
        return lerp(pigment*.89,half3(.92,.75,.56),saturate(.085 + patchTone*.21 + abrasion*.21));
    if (_PartFinish < 5.5) pigment = lerp(pigment * half3(.84,.83,.82),half3(.19,.079,.031),abrasion*.74);
    else if (_PartFinish < 6.5) pigment *= .87 + .36*patchTone;
    else if (_PartFinish < 7.5) pigment = lerp(pigment*.78,half3(.19,.087,.046),abrasion*.88);
    else if (_PartFinish > 9.5) pigment = lerp(pigment,half3(.086,.047,.029),abrasion);
    else if (_PartFinish > 8.5) return pigment * (.80 + fleck*.16 + patchTone*.13);
    return pigment * (1 + fleck*.21 + patchTone*.24);
}
#endif
