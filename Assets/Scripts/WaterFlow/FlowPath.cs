using System;
using UnityEngine;
using UnityEngine.Splines;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// The path and thickness of a water flow: the first spline of the <see cref="SplineContainer"/>, baked into a
/// <see cref="FlowPathLookup"/> that <see cref="WaterTube"/> (surface) and <see cref="FlowBubbles"/> both read.
///
/// Bakes by itself when the spline, the thickness or a setting changes, in the Editor and at runtime; otherwise
/// nothing is evaluated. Thickness is stored in the spline itself, per knot, so it follows inserted/removed knots.
/// A straight two-knot spline without thickness is a plain cylinder.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(SplineContainer))]
[AddComponentMenu("Showcase/Water Flow/Flow Path")]
public class FlowPath : MonoBehaviour
{
    /// <summary>Key of the thickness multipliers embedded in the spline.</summary>
    public const string ThicknessKey = "FlowThickness";

    static readonly int LengthId = Shader.PropertyToID("_FlowLength");
    static readonly int SpeedId = Shader.PropertyToID("_FlowSpeed");
    static readonly int PhaseId = Shader.PropertyToID("_FlowPhase");
    static readonly int ClosedId = Shader.PropertyToID("_FlowClosed");
    static readonly int SpanId = Shader.PropertyToID("_FlowSpan");

    [Tooltip("Radius of the tube. Each knot's thickness multiplies it.")]
    [SerializeField, Min(0.001f)] float radius = 0.25f;
    [Tooltip("Units per second along the spline, shared by water and bubbles. Negative flows backwards.")]
    [SerializeField] float flowSpeed = 0.6f;
    [Tooltip("Baked samples along the path. Raise it for long or very curved paths; each sample is also one ring of the water mesh.")]
    [SerializeField, Range(8, 256)] int samples = 64;
    [SerializeField, HideInInspector] FlowPathLookup lookup = new FlowPathLookup();

    SplineContainer container;
    bool dirty;
    float flowPhase;
    Vector2 span = FullSpan;

    /// <summary>Raised after the lookup was baked again.</summary>
    public event Action Baked;
    /// <summary>Span that shows the whole path, its soft ends included.</summary>
    public static readonly Vector2 FullSpan = new Vector2(-1000f, 1000f);

    /// <summary>Raised when only the flow speed or the visible span changed.</summary>
    public event Action FlowChanged;

    public FlowPathLookup Lookup => lookup;

    public SplineContainer Container
    {
        get
        {
            if (container == null) container = GetComponent<SplineContainer>();
            return container;
        }
    }

    public Spline Spline
    {
        get
        {
            SplineContainer c = Container;
            return c != null && c.Splines.Count > 0 ? c.Splines[0] : null;
        }
    }

    public float Radius
    {
        get => radius;
        set
        {
            radius = Mathf.Max(0.001f, value);
            MarkDirty();
        }
    }

    /// <summary>Can be animated: the pattern keeps its position instead of jumping when the speed changes.</summary>
    public float FlowSpeed
    {
        get => flowSpeed;
        set
        {
            if (value == flowSpeed) return;
            // Shaders compute phase + time * speed, kept continuous here. URP's _Time.y is Time.time when playing
            // and the real time in Edit mode.
            float now = Application.isPlaying ? Time.time : Time.realtimeSinceStartup;
            flowPhase += (flowSpeed - value) * now;
            flowSpeed = value;
            FlowChanged?.Invoke();
        }
    }

    /// <summary>
    /// Filled part of the path: x = tail, y = head, as 0..1 along it. May go past both ends, which lets the soft edges
    /// leave completely. Only read by the steam shaders; water is always full. Not saved.
    /// </summary>
    public Vector2 Span
    {
        get => span;
        set
        {
            if (value == span) return;
            span = value;
            FlowChanged?.Invoke();
        }
    }

    #region METHODS
    /// <summary>Thickness multiplier at a knot (1 = <see cref="Radius"/>).</summary>
    public float GetThickness(int knot)
    {
        Spline spline = Spline;
        if (spline == null || !spline.TryGetFloatData(ThicknessKey, out SplineData<float> data) || data.Count == 0) return 1f;
        return data.Evaluate(spline, knot, PathIndexUnit.Knot, new ThicknessInterpolator());
    }

    /// <summary>Sets the thickness multiplier at a knot; the other knots keep theirs.</summary>
    public void SetThickness(int knot, float thickness)
    {
        Spline spline = Spline;
        if (spline == null || knot < 0 || knot >= spline.Count) return;

        SplineData<float> data = spline.GetOrCreateFloatData(ThicknessKey);
        if (data.Count == 0) data.PathIndexUnit = PathIndexUnit.Knot;

        // Pin every knot first: with a single point, its value would apply to the whole path.
        for (int i = 0; i < spline.Count; i++)
        {
            if (FindPoint(data, i) < 0) data.Add(i, GetThickness(i));
        }
        data.SetDataPoint(FindPoint(data, knot), new DataPoint<float>(knot, Mathf.Max(0f, thickness)));
        MarkDirty();
    }

    /// <summary>Back to a constant radius.</summary>
    public void ResetThickness()
    {
        Spline spline = Spline;
        if (spline != null && spline.RemoveFloatData(ThicknessKey)) MarkDirty();
    }

    /// <summary>Bakes once on the next update, however many changes were made. Call it after editing the thickness data directly.</summary>
    public void MarkDirty()
    {
        dirty = true;
#if UNITY_EDITOR
        if (Application.isPlaying) return;
        // Not left to Update: in Edit mode that only runs when the Editor decides to update the player loop.
        EditorApplication.delayCall -= BakeInEditor;
        EditorApplication.delayCall += BakeInEditor;
#endif
    }

#if UNITY_EDITOR
    void BakeInEditor()
    {
        if (this == null || !isActiveAndEnabled || !dirty) return;
        Bake();
        EditorApplication.QueuePlayerLoopUpdate();   // redraws the Game view
        SceneView.RepaintAll();
    }
#endif

    /// <summary>Bakes right now.</summary>
    public void Bake()
    {
        dirty = false;
        Spline spline = Spline;
        SplineData<float> thickness = null;
        if (spline != null) spline.TryGetFloatData(ThicknessKey, out thickness);

        if (!lookup.Bake(spline, radius, thickness, samples)) return;
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            EditorUtility.SetDirty(this);
            PrefabUtility.RecordPrefabInstancePropertyModifications(this);
        }
#endif
        Baked?.Invoke();
    }

    /// <summary>Writes the flow properties both water shaders use.</summary>
    public void WriteFlow(MaterialPropertyBlock block)
    {
        block.SetFloat(LengthId, Mathf.Max(lookup.Length, 1e-4f));
        block.SetFloat(SpeedId, flowSpeed);
        block.SetFloat(PhaseId, flowPhase);
        block.SetFloat(ClosedId, lookup.Closed ? 1f : 0f);
        block.SetVector(SpanId, span);
    }

    static int FindPoint(SplineData<float> data, int knot)
    {
        for (int i = 0; i < data.Count; i++)
        {
            if (Mathf.Abs(data[i].Index - knot) < 1e-3f) return i;
        }
        return -1;
    }

    void OnSplineChanged(Spline spline, int knot, SplineModification modification)
    {
        if (spline == Spline) MarkDirty();
    }
    #endregion

    #region UNITY
    void OnEnable()
    {
        Spline.Changed += OnSplineChanged;
#if UNITY_EDITOR
        Undo.undoRedoPerformed += MarkDirty;
        // Catches a spline edited while this was disabled. Doesn't touch the scene when nothing changed.
        if (!Application.isPlaying) dirty = true;
#endif
        if (dirty || !lookup.IsValid) Bake();
    }

    void OnDisable()
    {
        Spline.Changed -= OnSplineChanged;
#if UNITY_EDITOR
        Undo.undoRedoPerformed -= MarkDirty;
#endif
    }

    void Update()
    {
        if (dirty) Bake();
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        MarkDirty();
        EditorApplication.delayCall += () =>
        {
            if (this != null) FlowChanged?.Invoke();
        };
    }
#endif
    #endregion
}
