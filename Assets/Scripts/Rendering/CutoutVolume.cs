using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// A box or sphere that cuts away everything inside it, on materials that support it: Showcase/Cutout, models shown
/// by <see cref="UnlitModel"/> (Play mode), and Showcase/WaterFlow + FlowBubbles (the water gets a water surface on the
/// cut). Move, rotate and scale it with the Transform, in the Editor or at runtime. Up to <see cref="MaxVolumes"/> at
/// once, for the whole scene.
/// </summary>
[ExecuteAlways]
[AddComponentMenu("Showcase/Cutout Volume")]
public class CutoutVolume : MonoBehaviour
{
    public enum VolumeShape { Box, Sphere }

    /// <summary>Same as CUTOUT_MAX in Cutout.hlsl.</summary>
    public const int MaxVolumes = 4;

    static readonly int WorldToLocalId = Shader.PropertyToID("_CutoutWorldToLocal");
    static readonly int LocalToWorldId = Shader.PropertyToID("_CutoutLocalToWorld");
    static readonly int ShapeId = Shader.PropertyToID("_CutoutShape");
    static readonly int CountId = Shader.PropertyToID("_CutoutCount");

    static readonly int SectionColorId = Shader.PropertyToID("_CutoutSectionColor");
    const string Keyword = "_SHOWCASE_CUTOUT";   // Showcase/UnlitModel

    static readonly List<CutoutVolume> active = new List<CutoutVolume>();
    static readonly Matrix4x4[] worldToLocal = new Matrix4x4[MaxVolumes];
    static readonly Matrix4x4[] localToWorld = new Matrix4x4[MaxVolumes];
    static readonly Vector4[] shapes = new Vector4[MaxVolumes];

    [SerializeField] VolumeShape shape = VolumeShape.Box;
    [Tooltip("Colour inside cut UnlitModel models. With several volumes, the first one enabled decides. Showcase/Cutout materials have their own.")]
    [SerializeField] Color modelSectionColor = new Color(0.85f, 0.35f, 0.2f);

    /// <summary>True while any volume is enabled.</summary>
    public static bool IsCutting => active.Count > 0;

    public VolumeShape Shape
    {
        get => shape;
        set => shape = value;
    }

    /// <summary>
    /// First point at or after <paramref name="distance"/> along the ray that isn't cut away. For picking: what lies in
    /// a volume can't be seen, so it shouldn't be hit either.
    /// </summary>
    public static float SkipCut(Ray ray, float distance)
    {
        int count = Mathf.Min(active.Count, MaxVolumes);
        // Leaving one volume can land in another: at most one pass per volume.
        for (int pass = 0; pass < count; pass++)
        {
            bool moved = false;
            for (int i = 0; i < count; i++)
            {
                if (!active[i].Intersect(ray, out float enter, out float exit)) continue;
                if (distance < enter || distance >= exit) continue;
                distance = exit;
                moved = true;
            }
            if (!moved) break;
        }
        return distance;
    }

    bool Intersect(Ray ray, out float enter, out float exit)
    {
        enter = float.NegativeInfinity;
        exit = float.PositiveInfinity;
        // Not normalized, so distances stay in world units.
        Matrix4x4 toLocal = Matrix.inverse;
        Vector3 origin = toLocal.MultiplyPoint3x4(ray.origin);
        Vector3 direction = toLocal.MultiplyVector(ray.direction);

        if (shape == VolumeShape.Sphere)
        {
            float a = direction.sqrMagnitude, b = Vector3.Dot(origin, direction), c = origin.sqrMagnitude - 0.25f;
            float root = b * b - a * c;
            if (root <= 0f) return false;
            root = Mathf.Sqrt(root);
            enter = (-b - root) / a;
            exit = (-b + root) / a;
            return true;
        }

        for (int axis = 0; axis < 3; axis++)
        {
            if (Mathf.Abs(direction[axis]) < 1e-8f)
            {
                if (Mathf.Abs(origin[axis]) > 0.5f) return false;
                continue;
            }
            float t1 = (-0.5f - origin[axis]) / direction[axis], t2 = (0.5f - origin[axis]) / direction[axis];
            enter = Mathf.Max(enter, Mathf.Min(t1, t2));
            exit = Mathf.Min(exit, Mathf.Max(t1, t2));
        }
        return exit > enter;
    }

    // Never zero (not invertible) or negative (the cut surface would face the wrong way).
    Vector3 Size
    {
        get
        {
            Vector3 s = transform.lossyScale;
            return new Vector3(Mathf.Max(Mathf.Abs(s.x), 1e-4f), Mathf.Max(Mathf.Abs(s.y), 1e-4f), Mathf.Max(Mathf.Abs(s.z), 1e-4f));
        }
    }

    Matrix4x4 Matrix => Matrix4x4.TRS(transform.position, transform.rotation, Size);

    // Right before rendering rather than in Update: never a frame late, and works for every Scene view repaint.
    static void OnBeginRendering(ScriptableRenderContext context, List<Camera> cameras) => Upload();

    static void Upload()
    {
        int count = Mathf.Min(active.Count, MaxVolumes);
        for (int i = 0; i < count; i++)
        {
            CutoutVolume volume = active[i];
            Vector4 data = volume.Size;
            data.w = volume.shape == VolumeShape.Sphere ? 1f : 0f;
            shapes[i] = data;
            localToWorld[i] = volume.Matrix;
            worldToLocal[i] = localToWorld[i].inverse;
        }
        Shader.SetGlobalFloat(CountId, count);
        if (count == 0) return;
        Shader.SetGlobalMatrixArray(WorldToLocalId, worldToLocal);
        Shader.SetGlobalMatrixArray(LocalToWorldId, localToWorld);
        Shader.SetGlobalVectorArray(ShapeId, shapes);
        Color section = active[0].modelSectionColor;
        Shader.SetGlobalVector(SectionColorId, QualitySettings.activeColorSpace == ColorSpace.Linear ? section.linear : section);
    }

    static void CuttingChanged()
    {
        if (IsCutting) Shader.EnableKeyword(Keyword);
        else Shader.DisableKeyword(Keyword);
        UnlitModelLighting.UpdateSections();
    }

    void OnEnable()
    {
        if (active.Count == 0) RenderPipelineManager.beginContextRendering += OnBeginRendering;
        active.Add(this);
        if (active.Count == 1) CuttingChanged();
        if (active.Count > MaxVolumes)
            Debug.LogWarning($"[CutoutVolume] Only {MaxVolumes} volumes can cut at once: '{name}' does nothing for now.", this);
    }

    void OnDisable()
    {
        active.Remove(this);
        if (active.Count > 0) return;
        CuttingChanged();
        RenderPipelineManager.beginContextRendering -= OnBeginRendering;
        Upload();
    }

#if UNITY_EDITOR
    void OnDrawGizmos() => DrawOutline(0.35f);
    void OnDrawGizmosSelected() => DrawOutline(1f);

    void DrawOutline(float alpha)
    {
        Gizmos.matrix = Matrix;
        Gizmos.color = new Color(1f, 0.55f, 0.2f, alpha);
        if (shape == VolumeShape.Sphere) Gizmos.DrawWireSphere(Vector3.zero, 0.5f);
        else Gizmos.DrawWireCube(Vector3.zero, Vector3.one);
    }
#endif
}
