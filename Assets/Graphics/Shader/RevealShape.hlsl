#ifndef SHOWCASE_REVEAL_SHAPE_INCLUDED
#define SHOWCASE_REVEAL_SHAPE_INCLUDED

// Shared reveal shape for Showcase/Hologram, Showcase/UnlitModel and Hidden/Showcase/RevealLit
// (driven by HologramReveal).
//   center.w < 0.5        : vertical  -> coordinate = world Y
//   0.5 <= center.w < 1.5 : spherical -> coordinate = distance to center.xyz
//   center.w >= 1.5       : cone      -> scanning cone, tip fixed at center.xyz, see RevealConeDistance
// dir (+1 / -1) flips the vertical/spherical sweep (bottom-to-top vs top-to-bottom, outward vs inward).
inline float RevealCoordinate(float3 positionWS, float4 center, float dir)
{
    float c = center.w >= 0.5 ? distance(positionWS, center.xyz) : positionWS.y;
    return c * dir;
}

// Scanning cone: the tip stays at the origin and the cone's surface sweeps like an umbrella turning inside out,
// from pointing along axis (opening angle 0) through flat (90 degrees) to pointing along -axis (180 degrees).
// Every direction from the tip is passed exactly once; what the surface has passed is revealed.
//   axis.xyz: unit vector toward where the sweep starts.
//   cone    : cos, sin of the current opening angle, and z = extra world units revealed ahead of the surface.
// Returns the signed world-space distance to the surface, negative where it has already passed.
float RevealConeDistance(float3 p, float3 axis, float4 cone)
{
    float along = dot(p, axis);
    float2 q = float2(length(p - axis * along), along);
    float side = q.x * cone.x - q.y * cone.y;
    // Beyond 90 degrees from the surface the closest point is the tip.
    float d = dot(q, cone.yx) >= 0.0 ? side : (side >= 0.0 ? length(q) : -length(q));
    return d - cone.z;
}

// How far a point is past a reveal front: <= 0 means revealed. One call per front (hologram / solid).
//   front: vertical/spherical front value (coordinate * dir is compared with it).
//   cone : state of the scanning cone for this front; only read in cone mode.
// Uniform branch on center.w: each mode only pays for its own math.
inline float RevealOffset(float3 positionWS, float4 center, float dir, float front, float4 axis, float4 cone)
{
    if (center.w >= 1.5)
        return RevealConeDistance(positionWS - center.xyz, axis.xyz, cone);
    return RevealCoordinate(positionWS, center, dir) - front;
}

float RevealHash13(float3 p)
{
    p = frac(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return frac((p.x + p.y) * p.z);
}

// Cheap 3D value noise, 0..1 (ALU only, no textures).
float RevealValueNoise(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = lerp(RevealHash13(i),                    RevealHash13(i + float3(1, 0, 0)), f.x);
    float b = lerp(RevealHash13(i + float3(0, 1, 0)), RevealHash13(i + float3(1, 1, 0)), f.x);
    float c = lerp(RevealHash13(i + float3(0, 0, 1)), RevealHash13(i + float3(1, 0, 1)), f.x);
    float d = lerp(RevealHash13(i + float3(0, 1, 1)), RevealHash13(i + float3(1, 1, 1)), f.x);
    return lerp(lerp(a, b, f.y), lerp(c, d, f.y), f.z);
}

// Offset added to the reveal coordinate so the front gets a ragged, slowly boiling edge.
// noise: x = scale (cells per world unit), y = amplitude (world units, 0 = off), z = speed.
// Range is -amplitude..+amplitude; HologramReveal pads the sweep by the amplitude so 0/1 stay clean.
// time is passed in (_Time.y) because RevealLit includes this before the URP core is included.
inline float RevealEdgeNoise(float3 positionWS, float4 noise, float time)
{
    if (noise.y <= 0.0) return 0.0;   // uniform branch: no noise cost when disabled
    float3 np = positionWS * noise.x + time * noise.z;
    float n = RevealValueNoise(np) * 0.65 + RevealValueNoise(np * 2.13 + 17.0) * 0.35;
    return (n * 2.0 - 1.0) * noise.y;
}

// ---- Hologram -> real material cross-fade -------------------------------------------------------------
// The real material fades in over a band `blend` world units wide behind the solid front, and the hologram
// fades out over the same band. The real material stays opaque (ZWrite on, no sorting issues, same cost on
// WebGL): its fade is a screen-space dither, which the additive hologram fading out on top of it smooths over.
// blend <= 0 gives the old hard edge.

// Interleaved gradient noise (Jimenez 2014): 0..1 per screen pixel, well spread, ALU only.
inline float RevealDither(float2 pixel)
{
    return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
}

// How much of the real material shows (0..1) at a pixel `behind` world units behind the solid front.
inline float RevealSolidCoverage(float behind, float blend)
{
    return blend > 0.0 ? smoothstep(0.0, blend, behind) : (behind >= 0.0 ? 1.0 : 0.0);
}

// Clip for the real material: keeps a `coverage` fraction of the pixels (all of them at 1, none at 0).
// pixel = SV_POSITION.xy. Every pass of a material must use it, so depth prepasses (depth priming) match.
inline void RevealClipSolid(float behind, float blend, float2 pixel)
{
    float coverage = RevealSolidCoverage(behind, blend);
    clip(coverage > RevealDither(pixel) ? 1.0 : -1.0);
}

#endif
