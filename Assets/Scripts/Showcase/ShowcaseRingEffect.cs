using System;
using UnityEngine;

/// <summary>
/// Two flat rings around the base of the opened object, turning in opposite directions at slightly different heights.
/// They fade and scale in together with the object's hologram reveal, and back out when it closes. Their size
/// is set when the object opens and stays the same while it is taken apart. Tools > Showcase > Add Ring Effect creates it.
///
/// WebGL: two quads (two draw calls) sharing a mesh and a material; bounds are measured once per opening.
/// </summary>
[DisallowMultipleComponent]
public class ShowcaseRingEffect : ShowcaseEffect
{
    [Serializable]
    struct Ring
    {
        [Tooltip("Radius, as a multiple of the circle that fits around the object's footprint (plus the distance).")]
        [Min(0.01f)] public float radius;
        [Tooltip("Height above the bottom of the bounding box, in world units. 0 = exactly at the bottom.")]
        public float height;
        [Tooltip("Degrees per second. Positive = clockwise seen from above, negative = counter-clockwise.")]
        public float speed;
        [Tooltip("Multiplies the material's opacity.")]
        [Range(0f, 1f)] public float opacity;
        [Tooltip("Seconds this ring waits before it fades and scales in. Hiding plays backwards: the last one in is the first one out.")]
        [Min(0f)] public float delay;

        [NonSerialized] public Transform transform;
        [NonSerialized] public MeshRenderer renderer;
        [NonSerialized] public float angle;
    }

    const float RetryDelay = 0.25f;
    const float FadePart = 0.4f;
    // CornerBracket.shader leaves a 4% margin around the texture; the quad makes up for it.
    const float QuadHalfSize = 0.52f;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    [SerializeField] Material material;
    [Tooltip("Gap between the object's footprint and a ring of radius 1, in world units.")]
    [SerializeField, Min(0f)] float distance = 0.5f;
    // The texture's notch reaches in to 0.8 of its radius: at 1.28 it stays just clear of the inner ring.
    [SerializeField] Ring outer = new Ring { radius = 1.28f, height = 0.3f, speed = 12f, opacity = 1f, delay = 0.2f };
    [SerializeField] Ring inner = new Ring { radius = 1f, height = 0f, speed = -18f, opacity = 0.35f };
    [Tooltip("Seconds each ring takes to fade and scale in, and back out.")]
    [SerializeField, Min(0.01f)] float fadeDuration = 0.6f;
    [Tooltip("Scale the rings grow from when showing and shrink to when hiding. Above 1 they close in from outside instead; 1 = fade only.")]
    [SerializeField, Min(0f)] float hiddenScale = 0.5f;

    Mesh mesh;
    MaterialPropertyBlock properties;
    float transitionTime;   // seconds into the show transition, delays included; runs back when hiding
    float nextMeasure;
    bool placed;
    Vector3 baseCenter;
    float radius;

    #region PRIVATE
    protected override void OnTargetChanged() => Hide();
    protected override void OnTargetHidden() => Hide();

    void Hide()
    {
        transitionTime = 0f;
        placed = false;
        nextMeasure = 0f;
        if (outer.renderer == null) return;   // before Awake, or destroyed
        outer.renderer.enabled = false;
        inner.renderer.enabled = false;
    }

    void Measure()
    {
        if (placed || Time.time < nextMeasure) return;
        nextMeasure = Time.time + RetryDelay;
        if (!TryGetBounds(out Bounds bounds)) return;

        Vector3 extents = bounds.extents;
        baseCenter = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        radius = Mathf.Sqrt(extents.x * extents.x + extents.z * extents.z) + distance;
        placed = true;
    }

    void Place(ref Ring ring, Color color)
    {
        ring.angle = Mathf.Repeat(ring.angle + ring.speed * Time.deltaTime, 360f);

        float shown = Mathf.Clamp01((transitionTime - ring.delay) / fadeDuration);
        bool visible = shown > 0f;
        if (ring.renderer.enabled != visible) ring.renderer.enabled = visible;
        if (!visible) return;

        // Ease out cubic: shoots out and settles; played backwards when hiding.
        float left = 1f - shown;
        float diameter = radius * 2f * ring.radius * Mathf.LerpUnclamped(hiddenScale, 1f, 1f - left * left * left);
        ring.transform.SetPositionAndRotation(baseCenter + Vector3.up * ring.height, Quaternion.Euler(0f, ring.angle, 0f));
        ring.transform.localScale = new Vector3(diameter, 1f, diameter);

        // Full opacity over the first part only, or the scaling would mostly go unseen.
        color.a *= ring.opacity * Mathf.SmoothStep(0f, 1f, shown / FadePart);
        properties.SetColor(BaseColorId, color);
        ring.renderer.SetPropertyBlock(properties);
    }

    void Create(ref Ring ring, string ringName)
    {
        var go = new GameObject(ringName, typeof(MeshFilter), typeof(MeshRenderer));
        ring.transform = go.transform;
        ring.transform.SetParent(transform, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;

        ring.renderer = go.GetComponent<MeshRenderer>();
        ring.renderer.sharedMaterial = material;
        ring.renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ring.renderer.receiveShadows = false;
        ring.renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        ring.renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        ring.renderer.enabled = false;
    }

    static Mesh CreateQuad()
    {
        const float s = QuadHalfSize;
        var quad = new Mesh { name = "Ring Quad", hideFlags = HideFlags.DontSave };
        quad.vertices = new[] { new Vector3(-s, 0f, -s), new Vector3(-s, 0f, s), new Vector3(s, 0f, s), new Vector3(s, 0f, -s) };
        quad.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
        quad.colors32 = new[] { (Color32)Color.white, (Color32)Color.white, (Color32)Color.white, (Color32)Color.white };
        quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        quad.UploadMeshData(true);
        return quad;
    }
    #endregion

    #region UNITY
    void Awake()
    {
        mesh = CreateQuad();
        properties = new MaterialPropertyBlock();
        Create(ref outer, "Outer Ring");
        Create(ref inner, "Inner Ring");
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        Hide();
    }

    void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
    }

    void Update()
    {
        bool show = IsTargetAppearing;
        if (!show && transitionTime <= 0f) return;

        if (show) Measure();
        if (!placed || material == null) return;

        float total = fadeDuration + Mathf.Max(outer.delay, inner.delay);
        transitionTime = Mathf.MoveTowards(transitionTime, show ? total : 0f, Time.deltaTime);

        Color color = material.GetColor(BaseColorId);
        Place(ref outer, color);
        Place(ref inner, color);
    }
    #endregion
}
