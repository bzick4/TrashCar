#ifndef JUNK_RACE_ALPINE_LIGHT
#define JUNK_RACE_ALPINE_LIGHT

// Inputs are linear colours, world-space vectors and metres. No dependencies
// on the benchmark's coordinates, road mask, camera pose or terrain generator.
half3 AlpineFill(half3 normal, half daylight)
{
    half up = saturate(normal.y * .65 + .35);
    half3 bounce = lerp(half3(.124,.101,.084), half3(.18,.238,.351), up);
    return bounce * lerp(.23, 1, daylight);
}

half3 AlpineAir(half3 lit, float3 cameraRay, float3 sunDir, half daylight)
{
    float distanceM = length(cameraRay);
    float3 view = cameraRay / max(0.01, distanceM);
    // Near contrast survives; low sight lines through the valley pick up
    // progressively cooler air. Keep snow bright above the haze.
    float opticalDepth = max(0, distanceM - 42) / 840;
    half airborne = 1 - exp2(-opticalDepth);
    half low = 1 - smoothstep(.005, .17, view.y);
    half weight = airborne * (.50 + .42 * low);
    half3 sky = lerp(half3(.118,.209,.355),half3(.172,.328,.74), airborne);
    half forward = saturate(dot(view.xz, sunDir.xz) / max(.1, length(sunDir.xz)));
    half warmth = smoothstep(.01,.62,forward) * saturate(1 - abs(view.y) * 2);
    sky = lerp(sky, half3(1.12,.555,.319), warmth * .85);
    return lerp(lit, sky * lerp(.09,1,daylight), weight);
}
#endif
