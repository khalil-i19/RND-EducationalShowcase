using System;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Splines;

/// <summary>
/// A spline baked into evenly spaced samples (by distance), in the spline's local space. Serialized with the
/// <see cref="FlowPath"/>, so builds read it directly and never evaluate the spline.
///
/// <see cref="data"/> is laid out as a texture of <see cref="RowCount"/> rows, uploaded as is for both water shaders:
/// row 0 = centre (xyz) and radius (w), row 1 = frame normal (xyz), row 2 = frame binormal (xyz).
/// </summary>
[Serializable]
public class FlowPathLookup
{
    public const int RowCount = 3;
    const float MinRadius = 1e-4f;

    [SerializeField] Vector4[] data;
    [SerializeField] int sampleCount;
    [SerializeField] float length;
    [SerializeField] bool closed;
    [SerializeField] Bounds bounds;

    public bool IsValid => sampleCount >= 2 && length > 0f && data != null && data.Length == sampleCount * RowCount;
    public Vector4[] Data => data;
    public int SampleCount => sampleCount;
    /// <summary>Path length in local units.</summary>
    public float Length => length;
    public bool Closed => closed;
    /// <summary>Local bounds of the whole tube.</summary>
    public Bounds Bounds => bounds;

    public float MaxRadius
    {
        get
        {
            float max = 0f;
            for (int i = 0; i < sampleCount; i++) max = Mathf.Max(max, data[i].w);
            return max;
        }
    }

    public Vector3 Center(int i) => data[i];
    public float Radius(int i) => data[i].w;
    public Vector3 Normal(int i) => data[sampleCount + i];
    public Vector3 Binormal(int i) => data[2 * sampleCount + i];

    /// <summary>Interpolated sample at <paramref name="t"/> (0..1 by distance).</summary>
    public void Evaluate(float t, out Vector3 center, out float radius, out Vector3 normal, out Vector3 binormal)
    {
        float x = Mathf.Clamp01(t) * (sampleCount - 1);
        int i = Mathf.Min((int)x, sampleCount - 2);
        float f = x - i;
        Vector4 p = Vector4.LerpUnclamped(data[i], data[i + 1], f);
        center = p;
        radius = p.w;
        normal = Vector3.LerpUnclamped(Normal(i), Normal(i + 1), f).normalized;
        binormal = Vector3.LerpUnclamped(Binormal(i), Binormal(i + 1), f).normalized;
    }

    /// <summary>True where the tube is thicker than its bend allows, so the inner side folds into itself.
    /// <paramref name="at"/> is the worst place (0..1).</summary>
    public bool HasFold(out float at)
    {
        at = 0f;
        float worst = 1f, spacing = length / Mathf.Max(1, sampleCount - 1);
        for (int i = 0; i < sampleCount - 1; i++)
        {
            float bend = Vector3.Angle(Vector3.Cross(Normal(i), Binormal(i)), Vector3.Cross(Normal(i + 1), Binormal(i + 1))) * Mathf.Deg2Rad;
            float ratio = bend * Mathf.Max(Radius(i), Radius(i + 1)) / spacing;
            if (ratio <= worst) continue;
            worst = ratio;
            at = (i + 0.5f) / (sampleCount - 1);
        }
        return worst > 1f;
    }

    /// <summary>
    /// Samples the spline again. <paramref name="thickness"/> multiplies <paramref name="baseRadius"/> along the path
    /// (null or empty = constant radius). Returns true if anything changed. Only allocates when the sample count changes.
    /// </summary>
    public bool Bake(Spline spline, float baseRadius, SplineData<float> thickness, int samples)
    {
        samples = Mathf.Max(2, samples);
        float newLength = spline != null && spline.Count >= 2 ? spline.GetLength() : 0f;
        if (newLength <= 1e-5f)
        {
            bool wasValid = sampleCount > 0;
            sampleCount = 0;
            length = 0f;
            data = Array.Empty<Vector4>();
            return wasValid;
        }

        bool changed = sampleCount != samples || length != newLength || closed != spline.Closed;
        if (data == null || data.Length != samples * RowCount) data = new Vector4[samples * RowCount];
        sampleCount = samples;
        length = newLength;
        closed = spline.Closed;

        bool hasThickness = thickness != null && thickness.Count > 0;
        float step = 1f / (samples - 1);
        Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
        Vector3 previousCenter = default, previousTangent = default, normal = default;
        Vector3 firstNormal = default;

        for (int i = 0; i < samples; i++)
        {
            // A closed path ends exactly where it starts, so the last sample repeats the first.
            float t = closed && i == samples - 1 ? 0f : i * step;
            spline.Evaluate(t, out float3 position, out float3 tangent3, out _);
            Vector3 center = position;
            Vector3 tangent = ((Vector3)tangent3).normalized;
            if (tangent == Vector3.zero) tangent = FallbackTangent(spline, t, previousTangent);

            float radius = baseRadius;
            if (hasThickness)
                radius *= thickness.Evaluate(spline, t, PathIndexUnit.Normalized, new ThicknessInterpolator());
            radius = Mathf.Max(radius, MinRadius);

            normal = i == 0 ? AnyPerpendicular(tangent)
                : TransportNormal(previousCenter, previousTangent, normal, center, tangent);
            if (i == 0) firstNormal = normal;

            changed |= Set(i, new Vector4(center.x, center.y, center.z, radius));
            SetFrame(i, normal, Vector3.Cross(tangent, normal));

            Vector3 extent = Vector3.one * radius;
            min = Vector3.Min(min, center - extent);
            max = Vector3.Max(max, center + extent);
            previousCenter = center;
            previousTangent = tangent;
        }

        // A transported frame comes back rotated around a loop: spread that twist evenly so the ends match.
        if (closed)
        {
            float twist = Vector3.SignedAngle(normal, firstNormal, previousTangent);
            for (int i = 0; i < samples; i++)
            {
                Vector3 n = Normal(i), b = Binormal(i);
                float angle = twist * i * step * Mathf.Deg2Rad;
                float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
                SetFrame(i, n * c + b * s, b * c - n * s);
            }
        }

        bounds.SetMinMax(min, max);
        return changed;
    }

    // Not compared: frames follow from the centres, so they only change when those do.
    void SetFrame(int i, Vector3 normal, Vector3 binormal)
    {
        data[sampleCount + i] = normal;
        data[2 * sampleCount + i] = binormal;
    }

    bool Set(int index, Vector4 value)
    {
        if (data[index].Equals(value)) return false;
        data[index] = value;
        return true;
    }

    static Vector3 FallbackTangent(Spline spline, float t, Vector3 previous)
    {
        float3 a = spline.EvaluatePosition(Mathf.Max(0f, t - 0.005f));
        float3 b = spline.EvaluatePosition(Mathf.Min(1f, t + 0.005f));
        Vector3 d = ((Vector3)(b - a)).normalized;
        if (d != Vector3.zero) return d;
        return previous != Vector3.zero ? previous : Vector3.forward;
    }

    static Vector3 AnyPerpendicular(Vector3 tangent)
    {
        Vector3 reference = Mathf.Abs(tangent.y) < 0.9f ? Vector3.up : Vector3.forward;
        return Vector3.ProjectOnPlane(reference, tangent).normalized;
    }

    // Rotation-minimizing frame (double reflection): no sudden twists, whatever the knot rotations are.
    static Vector3 TransportNormal(Vector3 p0, Vector3 t0, Vector3 n0, Vector3 p1, Vector3 t1)
    {
        Vector3 v1 = p1 - p0;
        float c1 = v1.sqrMagnitude;
        if (c1 > 1e-12f)
        {
            n0 -= 2f / c1 * Vector3.Dot(v1, n0) * v1;
            t0 -= 2f / c1 * Vector3.Dot(v1, t0) * v1;
        }
        Vector3 v2 = t1 - t0;
        float c2 = v2.sqrMagnitude;
        if (c2 > 1e-12f) n0 -= 2f / c2 * Vector3.Dot(v2, n0) * v2;
        n0 = Vector3.ProjectOnPlane(n0, t1);
        return n0.sqrMagnitude > 1e-8f ? n0.normalized : AnyPerpendicular(t1);
    }
}

/// <summary>
/// Eases between thickness points: no sharp edge at a knot, and never thicker or thinner than its neighbours.
/// (Splines 2.8.3's own SmoothStepFloat can't be used: it returns the 0..1 progress, not a value between a and b.)
/// </summary>
public struct ThicknessInterpolator : IInterpolator<float>
{
    public float Interpolate(float a, float b, float t) => math.lerp(a, b, t * t * (3f - 2f * t));
}
