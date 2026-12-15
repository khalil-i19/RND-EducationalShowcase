// Volumes that cut holes in every shader including this file. Filled in by CutoutVolume.cs (globals, no keywords, so
// no extra variants). With no volume in the scene the loop ends immediately.
#ifndef SHOWCASE_CUTOUT_INCLUDED
#define SHOWCASE_CUTOUT_INCLUDED

#define CUTOUT_MAX 4   // same as CutoutVolume.MaxVolumes

float4x4 _CutoutWorldToLocal[CUTOUT_MAX];   // local: unit cube / unit sphere, -0.5..0.5
float4x4 _CutoutLocalToWorld[CUTOUT_MAX];
float4 _CutoutShape[CUTOUT_MAX];            // xyz = world size, w = 0 box, 1 sphere
float _CutoutCount;

// Signed distance to one volume in world units: negative inside. (Approximate away from a stretched sphere.)
float CutoutVolumeDistance(int index, float3 positionWS)
{
    float3 p = mul(_CutoutWorldToLocal[index], float4(positionWS, 1.0)).xyz;
    float3 size = _CutoutShape[index].xyz;
    float3 d = (abs(p) - 0.5) * size;
    float box = length(max(d, 0.0)) + min(max(d.x, max(d.y, d.z)), 0.0);
    float ball = (length(p) - 0.5) * min(size.x, min(size.y, size.z));
    return _CutoutShape[index].w > 0.5 ? ball : box;
}

// Distance to the nearest volume, leaving out `skip` (-1 = none). clip() it to cut.
float CutoutDistance(float3 positionWS, int skip)
{
    float nearest = 1e6;
    int count = min((int)_CutoutCount, CUTOUT_MAX);
    for (int i = 0; i < CUTOUT_MAX; i++)
    {
        if (i >= count) break;
        if (i != skip) nearest = min(nearest, CutoutVolumeDistance(i, positionWS));
    }
    return nearest;
}

#endif
