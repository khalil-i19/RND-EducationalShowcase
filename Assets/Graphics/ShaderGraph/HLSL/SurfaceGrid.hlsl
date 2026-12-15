#ifndef SURFACE_GRID_INCLUDED
#define SURFACE_GRID_INCLUDED

// Surface grid for arbitrary (non-planar) meshes.
//
// Instead of projecting a 2D grid onto planes (triplanar, which smears and
// shows seams where the projections blend), the grid is a 3D lattice of
// planes x = k, y = k, z = k (k = multiples of CellSize). A line is drawn
// wherever the surface crosses one of those planes, so lines stay continuous
// across any curvature with no blend seams.
//
// For each axis the distance to the nearest lattice plane is converted to a
// distance *along the surface* by dividing by the tangential slope of that
// axis (sqrt(1 - n^2)). This keeps line thickness constant in world units
// even where the surface meets the plane at a grazing angle. Axes the surface
// is almost perpendicular to (e.g. Y on a flat floor) fade out, otherwise the
// whole face would light up when it lies on a lattice plane.
//
// Anti-aliasing follows the "pristine grid" idea: lines are never drawn
// thinner than ~1 pixel; instead they fade, and converge to their average
// coverage when cells get smaller than a pixel, so distant grids don't moire.

float SurfaceGrid_Axis(float coord, float tangentSlope, float halfWidthCells)
{
    // Screen-space change of the coordinate per pixel.
    float deriv = max(fwidth(coord), 1e-5);

    // Distance (in cell units, along the axis) to the nearest lattice plane.
    float dist = abs(frac(coord + 0.5) - 0.5);

    // Desired half width expressed along the axis: moving `s` cells along the
    // surface changes the coordinate by `s * tangentSlope`.
    float targetHW = halfWidthCells * tangentSlope;

    // Never thinner than ~1px, compensate by fading instead.
    float drawHW = max(targetHW, deriv * 0.5);
    float aa = deriv * 0.75;

    float lineMask = 1.0 - smoothstep(drawHW - aa, drawHW + aa, dist);
    lineMask *= saturate(targetHW / drawHW);

    // When a cell becomes smaller than a pixel, converge to average coverage.
    lineMask = lerp(lineMask, saturate(targetHW * 2.0), saturate(deriv * 2.0 - 1.0));

    // Fade the axis out where the surface lies (almost) on its lattice planes.
    lineMask *= smoothstep(0.05, 0.3, tangentSlope);

    return lineMask;
}

float SurfaceGrid_Lattice(float3 pos, float3 tangentSlope, float cellSize, float lineWidth)
{
    float3 coord = pos / cellSize;
    float halfWidthCells = 0.5 * lineWidth / cellSize;

    float gx = SurfaceGrid_Axis(coord.x, tangentSlope.x, halfWidthCells);
    float gy = SurfaceGrid_Axis(coord.y, tangentSlope.y, halfWidthCells);
    float gz = SurfaceGrid_Axis(coord.z, tangentSlope.z, halfWidthCells);

    return max(gx, max(gy, gz));
}

void SurfaceGrid_float(
    float3 PositionWS,
    float3 NormalWS,
    float  UseObjectSpace,
    float  CellSize,
    float  LineWidth,
    float  MajorEvery,
    float  MajorLineWidth,
    float4 BackgroundColor,
    float4 LineColor,
    float4 MajorLineColor,
    float  LineEmission,
    float3 ScrollSpeed,
    out float3 Color,
    out float3 Emission,
    out float  Alpha,
    out float  Mask)
{
    // Grid space: world (fixed lattice, good for level blockout) or object
    // (lattice moves/rotates/scales with the object).
    float3 posOS = TransformWorldToObject(PositionWS);
    float3 nrmOS = TransformWorldToObjectNormal(NormalWS, true);

    float useOS = step(0.5, UseObjectSpace);
    float3 pos = lerp(PositionWS, posOS, useOS);
    float3 nrm = normalize(lerp(NormalWS, nrmOS, useOS));

    // Scroll the lattice along each grid-space axis (units per second).
    // On a floor X/Z act as U/V; on a wall facing Z, X/Y do.
    pos -= ScrollSpeed * _TimeParameters.x;

    // Tangential slope of each axis along the surface, in [0, 1].
    float3 tangentSlope = sqrt(saturate(1.0 - nrm * nrm));

    float cellSize  = max(CellSize, 1e-4);
    float majorSize = cellSize * max(round(MajorEvery), 1.0);

    float minorMask = SurfaceGrid_Lattice(pos, tangentSlope, cellSize, max(LineWidth, 0.0));
    float majorMask = MajorEvery >= 1.0
        ? SurfaceGrid_Lattice(pos, tangentSlope, majorSize, max(MajorLineWidth, 0.0))
        : 0.0;

    float minorA = minorMask * LineColor.a;
    float majorA = majorMask * MajorLineColor.a;

    Color = lerp(BackgroundColor.rgb, LineColor.rgb, minorA);
    Color = lerp(Color, MajorLineColor.rgb, majorA);

    float3 lineGlow = lerp(LineColor.rgb * minorA, MajorLineColor.rgb, majorA);
    Emission = lineGlow * LineEmission;
    // The graph is Unlit (no Emission block): Color is the final colour, glow included (HDR, so lines still bloom).
    // Emission stays a separate output for graphs that want it on its own.
    Color += Emission;

    Mask  = max(minorMask, majorMask);
    Alpha = max(BackgroundColor.a, max(minorA, majorA));
}

void SurfaceGrid_half(
    half3 PositionWS,
    half3 NormalWS,
    half  UseObjectSpace,
    half  CellSize,
    half  LineWidth,
    half  MajorEvery,
    half  MajorLineWidth,
    half4 BackgroundColor,
    half4 LineColor,
    half4 MajorLineColor,
    half  LineEmission,
    half3 ScrollSpeed,
    out half3 Color,
    out half3 Emission,
    out half  Alpha,
    out half  Mask)
{
    float3 c, e;
    float a, m;
    SurfaceGrid_float(PositionWS, NormalWS, UseObjectSpace, CellSize, LineWidth, MajorEvery,
        MajorLineWidth, BackgroundColor, LineColor, MajorLineColor, LineEmission, ScrollSpeed, c, e, a, m);
    Color = c;
    Emission = e;
    Alpha = a;
    Mask = m;
}

#endif // SURFACE_GRID_INCLUDED
