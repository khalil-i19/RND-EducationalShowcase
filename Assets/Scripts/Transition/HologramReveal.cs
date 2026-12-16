using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Rendering;
using Unity.Cinemachine;

public enum HologramRevealShape
{
    /// <summary>A horizontal front sweeps along world Y.</summary>
    Vertical,
    /// <summary>A spherical front grows from (or shrinks toward) a center point.</summary>
    Spherical,
    /// <summary>
    /// A cone scans through the object: its tip stays at the middle of the bounds while its circular rim grows along
    /// the bottom, climbs the sides, then shrinks over the top. Everything the cone's surface has passed is revealed.
    /// </summary>
    Cone,
}

public enum HologramRevealDirection
{
    BottomToTop,
    TopToBottom,
}

public enum HologramRevealSphereDirection
{
    Outward,
    Inward,
}

public enum HologramRevealRange
{
    /// <summary>
    /// Vertical: bounds bottom to top. Spherical: nearest to farthest point of the bounds from the center.
    /// </summary>
    Bounds,
    /// <summary>Use <c>customRange</c>: heights relative to the pivot (vertical) or radii (spherical).</summary>
    Custom,
}

public enum HologramRevealSphereCenter
{
    BoundsCenter,
    /// <summary>Center of the bounds' bottom face: reads as rising out of the ground.</summary>
    BoundsBottom,
    Pivot,
    /// <summary>Position of <c>sphereCenterTransform</c> (followed live, so it may move).</summary>
    Transform,
}

/// <summary>
/// "Show" / "Hide" transition for a 3D object and all its child MeshRenderers.
/// Show: the object starts fully masked, a hologram sweeps in (vertically or as a growing sphere, see
/// <see cref="HologramRevealShape"/>), and once the hologram has
/// covered <see cref="solidStartAt"/> of the object the real materials sweep in behind it.
/// Hide: the exact same animation played in reverse.
///
/// Progress 0 = hidden, 1 = shown. While 0 &lt; progress &lt; 1 the real materials are temporarily
/// swapped for RevealLit instances (URP/Lit + reveal clip) and a hologram copy of each mesh is drawn.
/// At 0 or 1 the original materials are restored and the extra renderers are switched off, so an idle
/// object costs nothing extra.
/// </summary>
[DisallowMultipleComponent]
public class HologramReveal : MonoBehaviour
{
    [Header("Materials")]
    [Tooltip("Template material using the Showcase/Hologram shader. An instance is made at runtime.")]
    [SerializeField] Material hologramMaterial;
    [Tooltip("Hidden/Showcase/RevealLit. Must be referenced here so it is included in builds.")]
    [SerializeField] Shader revealLitShader;
    [Tooltip("Depth prepass for the hologram: hides its own inner/back faces for a cleaner shell. Costs one extra draw per sub-mesh while transitioning.")]
    [SerializeField] bool hologramHidesInnerFaces = true;

    [Header("Timing")]
    [SerializeField, Min(0.01f)] float duration = 3f;
    [Tooltip("Normalized time at which the hologram sweep reaches the end of the object.")]
    [SerializeField, Range(0.1f, 1f)] float hologramPhaseEnd = 0.65f;
    [Tooltip("Hologram progress at which the real material starts revealing (0.75 = after 3/4 of the object).")]
    [SerializeField, Range(0f, 1f)] float solidStartAt = 0.75f;
    [Tooltip("World units over which the hologram cross-fades into the real material behind the solid front (the real material dithers in while the hologram fades out). 0 = hard edge. The sweep range is padded by this amount automatically.")]
    [SerializeField, Min(0f)] float materialBlendWidth = 0.25f;
    [Tooltip("Applied over the whole transition. Hide plays it backwards, so it is an exact reverse of Show.")]
    [SerializeField] AnimationCurve easing = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    [Header("Shape")]
    [SerializeField] HologramRevealShape shape = HologramRevealShape.Vertical;
    [Tooltip("Bounds: the sweep exactly spans the object's renderers. Custom: use Custom Range.")]
    [SerializeField] HologramRevealRange range = HologramRevealRange.Bounds;
    [Tooltip("Used when Range = Custom.\nVertical: (start, end) heights relative to the pivot's Y; Direction picks which end is the start.\nSpherical: (start, end) radii around the center.")]
    [SerializeField] Vector2 customRange = new Vector2(0f, 2f);
    [Tooltip("World units added beyond the range so the glowing edges fully leave the mesh at 0 and 1.")]
    [SerializeField, Min(0f)] float edgePadding = 0.06f;

    [Header("Edge Noise")]
    [Tooltip("How far (world units) the front is pushed back and forth by noise, giving a ragged edge. 0 = straight edge (no noise cost). The sweep range is padded by this amount automatically.")]
    [SerializeField, Min(0f)] float edgeNoiseAmplitude = 0f;
    [Tooltip("Noise cells per world unit: higher = smaller, busier blobs.")]
    [SerializeField, Min(0.001f)] float edgeNoiseScale = 1.5f;
    [Tooltip("How fast the noise drifts (boils) over time. 0 = frozen pattern.")]
    [SerializeField] float edgeNoiseSpeed = 0.4f;

    [Header("Vertical")]
    [SerializeField] HologramRevealDirection direction = HologramRevealDirection.BottomToTop;

    [Header("Spherical")]
    [SerializeField] HologramRevealSphereDirection sphereDirection = HologramRevealSphereDirection.Outward;
    [SerializeField] HologramRevealSphereCenter sphereCenter = HologramRevealSphereCenter.BoundsBottom;
    [Tooltip("Used when Sphere Center = Transform.")]
    [SerializeField] Transform sphereCenterTransform;
    [Tooltip("Added to the center, in this object's local axes (world units, not scaled).")]
    [SerializeField] Vector3 sphereCenterOffset;

    [Header("Cone")]
    [Tooltip("Direction the scan travels, in this object's local axes. (0,1,0) = the circle grows on the floor, climbs, and closes at the top. The tip is always the middle of the object's bounds, and the cone sizes itself to them (Range is not used).")]
    [SerializeField] Vector3 coneAxis = Vector3.up;
    [Tooltip("Sweep progress at which the circle has reached its full size and starts climbing.")]
    [SerializeField, Range(0.01f, 0.98f)] float coneGrowEnd = 0.4f;
    [Tooltip("Sweep progress at which the circle has reached the top and starts shrinking. Kept above Cone Grow End.")]
    [SerializeField, Range(0.02f, 0.99f)] float coneShrinkStart = 0.6f;
    [Tooltip("Moves the tip away from the middle of the bounds, in this object's local axes (world units, not scaled).")]
    [SerializeField] Vector3 coneTipOffset;

    [Header("Camera")]
    [Tooltip("Show from fully hidden waits until the Cinemachine camera has finished blending, so the reveal starts once the camera has arrived. For the reverse (hide first, then move the camera), switch the virtual camera off from On Hide Complete.")]
    [SerializeField] bool showAfterCameraBlend = true;
    [Tooltip("Optional. Empty = the CinemachineBrain on the main camera (or the first one in the scene).")]
    [SerializeField] CinemachineBrain cameraBrain;
    [Tooltip("Safety cap (unscaled seconds) on how long Show waits for the camera.")]
    [SerializeField, Min(0f)] float maxCameraWait = 5f;

    [Header("State")]
    [SerializeField] bool startHidden = true;

    public UnityEvent OnShowComplete;
    public UnityEvent OnHideComplete;

    /// <summary>Current visual progress: 0 hidden, 1 fully shown.</summary>
    public float Progress { get; private set; } = 1f;
    public bool IsPlaying => playDirection != 0 || waitingForCamera;
    /// <summary>Show was requested and is waiting for the camera blend to finish.</summary>
    public bool IsWaitingForCamera => waitingForCamera;

    static readonly int HoloFrontId = Shader.PropertyToID("_HoloFront");
    static readonly int SolidFrontId = Shader.PropertyToID("_SolidFront");
    static readonly int RevealFrontId = Shader.PropertyToID("_RevealFront");
    static readonly int RevealDirId = Shader.PropertyToID("_RevealDir");
    static readonly int RevealCenterId = Shader.PropertyToID("_RevealCenter");
    static readonly int RevealNoiseId = Shader.PropertyToID("_RevealNoise");
    static readonly int RevealAxisId = Shader.PropertyToID("_RevealAxis");
    static readonly int RevealConeId = Shader.PropertyToID("_RevealCone");
    static readonly int HoloConeId = Shader.PropertyToID("_HoloCone");
    static readonly int SolidConeId = Shader.PropertyToID("_SolidCone");
    static readonly int RevealBlendId = Shader.PropertyToID("_RevealBlend");

    enum Mode { None, Hidden, Transition, Shown }

    class Slot
    {
        public MeshRenderer renderer;
        public Material[] originalMaterials;
        public Material[] revealMaterials;
        public GameObject hologramObject;
    }

    readonly List<Slot> slots = new List<Slot>();
    readonly List<Material> revealInstances = new List<Material>();
    Material hologramInstance;
    bool initialized;
    Mode mode = Mode.None;
    bool holdsCompileGuard;   // see TransitionShaderCompileGuard

    // World AABB of the renderers, stored relative to transform.position so the object can move.
    Bounds relativeBounds;

    float linearTime = 1f;   // un-eased timeline position (0..1)
    int playDirection;       // +1 showing, -1 hiding, 0 idle

    // Show queued behind a camera blend (see showAfterCameraBlend).
    bool waitingForCamera;
    int cameraWaitFrames;
    float cameraWaitDeadline;
    bool brainSearched;

    // A virtual camera switched on in the same event as Show() is only picked up by the brain in its
    // next LateUpdate, so the blend may not have started yet: skip this many frames before polling it.
    const int CameraPickupFrames = 2;

    #region PUBLIC
    /// <summary>
    /// Plays Show. Forces this GameObject and component on first, so it can animate after being disabled.
    /// From fully hidden (and with Show After Camera Blend on) it first waits for the camera blend to finish.
    /// </summary>
    public void Show()
    {
        EnsureActive();
        EnsureInitialized();
        // <= 0: a Hide called while already hidden (e.g. from an On Disable event as the object is switched off) never gets
        // to finish, and must not make this look like a hide in progress, which would skip the wait.
        if (showAfterCameraBlend && playDirection <= 0 && Progress <= 0f)
        {
            playDirection = 0;
            linearTime = 0f;
            waitingForCamera = true;
            cameraWaitFrames = CameraPickupFrames;
            cameraWaitDeadline = Time.unscaledTime + maxCameraWait;
            return;
        }
        waitingForCamera = false;
        playDirection = 1;
    }

    /// <summary>Plays Hide (cancels a Show still waiting for the camera). Forces this GameObject and component on first, so it can animate even when hidden from a disable.</summary>
    public void Hide() { EnsureActive(); EnsureInitialized(); waitingForCamera = false; playDirection = -1; }

    /// <summary>
    /// Hide, but only if this object is active and shown (or showing). Unlike <see cref="Hide"/> it never turns the
    /// object on, so one shared "Back" event can call it on every model and only the one on screen plays (and raises
    /// <see cref="OnHideComplete"/>).
    /// </summary>
    public void HideIfVisible()
    {
        if (!isActiveAndEnabled) return;
        if (Progress <= 0f && playDirection == 0 && !waitingForCamera) return;
        Hide();
    }

    /// <summary>
    /// Forces this GameObject active and this component enabled. Only affects this object itself:
    /// an inactive parent still keeps it from rendering/updating.
    /// </summary>
    public void EnsureActive()
    {
        if (!gameObject.activeSelf) gameObject.SetActive(true);
        if (!enabled) enabled = true;
    }

    public void ShowInstant() { waitingForCamera = false; playDirection = 0; linearTime = 1f; SetProgressInternal(1f); }
    public void HideInstant() { waitingForCamera = false; playDirection = 0; linearTime = 0f; SetProgressInternal(0f); }

    /// <summary>Drive the transition externally (e.g. from a tween). Stops the built-in playback.</summary>
    public void SetProgress(float progress)
    {
        waitingForCamera = false;
        playDirection = 0;
        linearTime = Mathf.Clamp01(progress);
        SetProgressInternal(linearTime);
    }

    /// <summary>Re-measure the object's bounds (call after scaling/rotating it or changing its parts).</summary>
    public void RecalculateBounds()
    {
        if (!initialized) return;

        bool any = false;
        Bounds b = default;
        foreach (var slot in slots)
        {
            // Also works while hidden (renderers switched off).
            if (!SceneViewController.TryGetWorldBounds(slot.renderer, out Bounds r)) continue;
            if (!any) { b = r; any = true; }
            else b.Encapsulate(r);
        }
        if (!any) b = new Bounds(transform.position, Vector3.zero);
        b.center -= transform.position;
        relativeBounds = b;
    }

    /// <summary>Current world-space bounds the transition is measured against.</summary>
    public Bounds WorldBounds
    {
        get
        {
            var b = relativeBounds;
            b.center += transform.position;
            return b;
        }
    }
    #endregion

    #region UNITY
    void Awake()
    {
        EnsureInitialized();
        if (startHidden) HideInstant();
        else ShowInstant();
    }

    void Update()
    {
        if (waitingForCamera)
        {
            if (cameraWaitFrames > 0) { cameraWaitFrames--; return; }
            if (IsCameraBlending() && Time.unscaledTime < cameraWaitDeadline) return;
            waitingForCamera = false;
            playDirection = 1;
        }

        if (playDirection == 0) return;

        linearTime += playDirection * Time.deltaTime / duration;
        if (linearTime >= 1f || linearTime <= 0f)
        {
            linearTime = Mathf.Clamp01(linearTime);
            int finished = playDirection;
            playDirection = 0;
            SetProgressInternal(linearTime);
            if (finished > 0) OnShowComplete?.Invoke();
            else OnHideComplete?.Invoke();
            return;
        }

        SetProgressInternal(easing != null ? easing.Evaluate(linearTime) : linearTime);
    }

    void OnDestroy()
    {
        if (holdsCompileGuard) { holdsCompileGuard = false; TransitionShaderCompileGuard.Hold(false); }

        // Put the real materials back in case the object outlives this component.
        foreach (var slot in slots)
        {
            if (slot.renderer != null)
            {
                slot.renderer.sharedMaterials = slot.originalMaterials;
                slot.renderer.enabled = true;
            }
            if (slot.hologramObject != null) Destroy(slot.hologramObject);
        }
        foreach (var m in revealInstances) Destroy(m);
        if (hologramInstance != null) Destroy(hologramInstance);
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (revealLitShader == null) revealLitShader = Shader.Find("Hidden/Showcase/RevealLit");
        if (hologramInstance != null)
            hologramInstance.SetShaderPassEnabled("SRPDefaultUnlit", hologramHidesInnerFaces);
    }
#endif
    #endregion

    #region INTERNAL
    void EnsureInitialized()
    {
        if (initialized) return;
        initialized = true;

        if (hologramMaterial == null || revealLitShader == null)
        {
            Debug.LogError($"[HologramReveal] '{name}' needs a hologram material and the RevealLit shader assigned.", this);
            return;
        }

        hologramInstance = new Material(hologramMaterial) { name = hologramMaterial.name + " (Reveal)" };
        hologramInstance.SetShaderPassEnabled("SRPDefaultUnlit", hologramHidesInnerFaces);

        var revealByOriginal = new Dictionary<Material, Material>();
        var renderers = GetComponentsInChildren<MeshRenderer>(true);

        foreach (var r in renderers)
        {
            var filter = r.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            if (r.isPartOfStaticBatch)
                Debug.LogWarning($"[HologramReveal] '{r.name}' is static-batched; its hologram copy will be wrong. Untick Batching Static.", r);

            var originals = r.sharedMaterials;
            var reveals = new Material[originals.Length];
            var holos = new Material[originals.Length];

            for (int i = 0; i < originals.Length; i++)
            {
                holos[i] = hologramInstance;
                reveals[i] = GetOrCreateReveal(originals[i], revealByOriginal);
            }

            var holoGo = new GameObject(r.name + " (Hologram)");
            holoGo.hideFlags = HideFlags.DontSave;
            holoGo.layer = r.gameObject.layer;
            holoGo.transform.SetParent(r.transform, false);
            holoGo.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            var holoRenderer = holoGo.AddComponent<MeshRenderer>();
            holoRenderer.sharedMaterials = holos;
            holoRenderer.shadowCastingMode = ShadowCastingMode.Off;
            holoRenderer.receiveShadows = false;
            holoRenderer.lightProbeUsage = LightProbeUsage.Off;
            holoRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            holoGo.SetActive(false);

            slots.Add(new Slot
            {
                renderer = r,
                originalMaterials = originals,
                revealMaterials = reveals,
                hologramObject = holoGo,
            });
        }

        RecalculateBounds();
    }

    Material GetOrCreateReveal(Material original, Dictionary<Material, Material> revealByOriginal)
    {
        if (original == null) return null;
        if (revealByOriginal.TryGetValue(original, out var reveal)) return reveal;

        // Copy keeps every same-named property (textures, colors, blend state...).
        reveal = new Material(original) { name = original.name + " (Reveal)" };
        if (UnlitModelLighting.IsUnlitMaterial(original))
        {
            // Unlit models stay unlit while revealing: same shader, reveal clip switched on.
            reveal.EnableKeyword(UnlitModelLighting.RevealKeyword);
        }
        else
        {
            reveal.shader = revealLitShader;
            reveal.shaderKeywords = original.shaderKeywords;
        }
        reveal.renderQueue = original.renderQueue;
        revealByOriginal.Add(original, reveal);
        revealInstances.Add(reveal);
        return reveal;
    }

    /// <summary>
    /// Replaces the "real" materials this component restores after a transition (e.g. lit to unlit, see
    /// <see cref="UnlitModelLighting"/>), rebuilds the reveal copies and re-applies the current state.
    /// Does nothing before initialization: the renderers' current materials are captured then.
    /// </summary>
    public void RemapMaterials(System.Func<Material, Material> map)
    {
        if (!initialized || hologramInstance == null || map == null) return;

        bool changed = false;
        foreach (var slot in slots)
        {
            for (int i = 0; i < slot.originalMaterials.Length; i++)
            {
                var mapped = map(slot.originalMaterials[i]);
                if (mapped == slot.originalMaterials[i]) continue;
                slot.originalMaterials[i] = mapped;
                changed = true;
            }
        }
        if (!changed) return;

        foreach (var m in revealInstances) Destroy(m);
        revealInstances.Clear();
        var revealByOriginal = new Dictionary<Material, Material>();
        foreach (var slot in slots)
        {
            for (int i = 0; i < slot.originalMaterials.Length; i++)
                slot.revealMaterials[i] = GetOrCreateReveal(slot.originalMaterials[i], revealByOriginal);
        }

        // Force SetMode to reassign materials, and refresh the reveal fronts on the new copies.
        mode = Mode.None;
        SetProgressInternal(Progress);
    }

    bool IsCameraBlending()
    {
        if (cameraBrain == null && !brainSearched)
        {
            // One-time lookup (not per frame): main camera first, then any brain in the scene.
            brainSearched = true;
            var cam = Camera.main;
            if (cam != null) cameraBrain = cam.GetComponent<CinemachineBrain>();
            if (cameraBrain == null) cameraBrain = FindAnyObjectByType<CinemachineBrain>();
        }
        return cameraBrain != null && cameraBrain.isActiveAndEnabled && cameraBrain.IsBlending;
    }

    void SetProgressInternal(float progress)
    {
        EnsureInitialized();
        if (hologramInstance == null) return;

        Progress = progress;

        if (progress <= 0f) { SetMode(Mode.Hidden); return; }
        if (progress >= 1f) { SetMode(Mode.Shown); return; }

        // Hologram sweeps over [0, hologramPhaseEnd]; the real material starts once the hologram
        // reached solidStartAt and finishes at 1. Since it starts later and ends later on a straight
        // timeline it can never overtake the hologram, but clamp anyway in case of tweaked values.
        float holoP = Mathf.Clamp01(progress / hologramPhaseEnd);
        float solidStartTime = hologramPhaseEnd * solidStartAt;
        float solidP = solidStartTime >= 1f ? 0f : Mathf.Clamp01((progress - solidStartTime) / (1f - solidStartTime));
        solidP = Mathf.Min(solidP, holoP);

        // The object may have been scaled, moved or re-posed since the last transition (e.g. a model loaded at runtime).
        if (mode != Mode.Transition) RecalculateBounds();
        SetMode(Mode.Transition);

        GetSweep(WorldBounds, true, out float start, out float end, out float dir, out Vector4 center);
        var noise = new Vector4(edgeNoiseScale, edgeNoiseAmplitude, edgeNoiseSpeed, 0f);

        float holoFront = Mathf.LerpUnclamped(start, end, holoP);
        float solidFront = Mathf.LerpUnclamped(start, end, solidP);

        hologramInstance.SetFloat(HoloFrontId, holoFront);
        hologramInstance.SetFloat(SolidFrontId, solidFront);
        hologramInstance.SetFloat(RevealDirId, dir);
        hologramInstance.SetVector(RevealCenterId, center);
        hologramInstance.SetVector(RevealNoiseId, noise);
        hologramInstance.SetFloat(RevealBlendId, materialBlendWidth);

        // Cone: the fronts above are unused; each layer gets its own cone angle instead.
        Vector4 axis = Vector4.zero, holoCone = Vector4.zero, solidCone = Vector4.zero;
        if (shape == HologramRevealShape.Cone)
        {
            GetCone(WorldBounds, out _, out Vector3 scanDir, out float radius, out float below, out float above);
            axis = -scanDir;   // the shader measures the angle from where the sweep starts
            holoCone = ConeAt(holoP, radius, below, above);
            solidCone = ConeAt(solidP, radius, below, above);
            hologramInstance.SetVector(RevealAxisId, axis);
            hologramInstance.SetVector(HoloConeId, holoCone);
            hologramInstance.SetVector(SolidConeId, solidCone);
        }

        for (int i = 0; i < revealInstances.Count; i++)
        {
            revealInstances[i].SetFloat(RevealFrontId, solidFront);
            revealInstances[i].SetFloat(RevealDirId, dir);
            revealInstances[i].SetVector(RevealCenterId, center);
            revealInstances[i].SetVector(RevealNoiseId, noise);
            revealInstances[i].SetFloat(RevealBlendId, materialBlendWidth);
            if (shape == HologramRevealShape.Cone)
            {
                revealInstances[i].SetVector(RevealAxisId, axis);
                revealInstances[i].SetVector(RevealConeId, solidCone);
            }
        }

        // Skip draw calls for layers that are fully masked right now.
        bool solidVisible = solidP > 0f;
        bool holoVisible = holoP > 0f && solidP < 1f;
        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            if (slot.renderer.enabled != solidVisible) slot.renderer.enabled = solidVisible;
            if (slot.hologramObject.activeSelf != holoVisible) slot.hologramObject.SetActive(holoVisible);
        }
    }

    /// <summary>
    /// The sweep in shader terms: the front moves from <paramref name="start"/> to <paramref name="end"/> along
    /// coordinate * <paramref name="dir"/>, where the coordinate is world Y or the distance to center.xyz
    /// (center.w = 1 for spherical). See RevealShape.hlsl.
    /// </summary>
    /// <param name="padded">Include edge padding + noise amplitude (false: the raw range, for gizmos).</param>
    void GetSweep(Bounds b, bool padded, out float start, out float end, out float dir, out Vector4 center)
    {
        float near, far;   // coordinate range before the direction flip
        float pad = padded ? SweepPadding : 0f;

        if (shape == HologramRevealShape.Cone)
        {
            // The shader gets the cone's angle directly (see ConeAt); start/end only feed the unused fronts.
            GetCone(b, out Vector3 tip, out _, out _, out _, out _);
            center = new Vector4(tip.x, tip.y, tip.z, 2f);
            start = 0f; end = 1f; dir = 1f;
            return;
        }

        if (shape == HologramRevealShape.Spherical)
        {
            Vector3 c = GetSphereCenter(b);
            center = new Vector4(c.x, c.y, c.z, 1f);

            if (range == HologramRevealRange.Custom)
            {
                near = Mathf.Max(0f, Mathf.Min(customRange.x, customRange.y));
                far = Mathf.Max(0f, Mathf.Max(customRange.x, customRange.y));
            }
            else
            {
                near = Mathf.Sqrt(b.SqrDistance(c));   // 0 when the center is inside the bounds
                far = Vector3.Max(b.max - c, c - b.min).magnitude;
            }
            // Not clamped at 0: with noise the front must start below 0 for nothing to show at progress 0.
            near -= pad;
            far += pad;
            dir = sphereDirection == HologramRevealSphereDirection.Outward ? 1f : -1f;
        }
        else
        {
            center = Vector4.zero;

            if (range == HologramRevealRange.Custom)
            {
                float baseY = transform.position.y;
                near = baseY + Mathf.Min(customRange.x, customRange.y);
                far = baseY + Mathf.Max(customRange.x, customRange.y);
            }
            else
            {
                near = b.min.y;
                far = b.max.y;
            }
            near -= pad;
            far += pad;
            dir = direction == HologramRevealDirection.BottomToTop ? 1f : -1f;
        }

        // Shader compares coordinate * dir, so a reversed sweep runs from -far to -near.
        if (dir > 0f) { start = near; end = far; }
        else { start = -far; end = -near; }
    }

    /// <summary>
    /// Scanning cone: tip (middle of the bounds), scan direction, and the cylinder its rim travels along. The
    /// cylinder encloses the bounds: <paramref name="radius"/> around the axis, from <paramref name="below"/> behind
    /// the tip to <paramref name="above"/> ahead of it. It only sets the pacing: the cone passes every direction from
    /// the tip, so the whole object is always covered whatever its shape.
    /// </summary>
    void GetCone(Bounds b, out Vector3 tip, out Vector3 scanDir, out float radius, out float below, out float above)
    {
        scanDir = transform.rotation * coneAxis;
        if (scanDir.sqrMagnitude < 1e-8f) scanDir = Vector3.up;
        else scanDir.Normalize();

        tip = b.center + transform.rotation * coneTipOffset;

        // Never 0, so flat, thin or empty objects still give a defined angle.
        radius = below = above = Mathf.Max(b.size.magnitude * 0.01f, 1e-3f);
        Vector3 min = b.min, max = b.max;
        for (int i = 0; i < 8; i++)
        {
            Vector3 d = BoundsCorner(min, max, i) - tip;
            float along = Vector3.Dot(d, scanDir);
            below = Mathf.Max(below, -along);
            above = Mathf.Max(above, along);
            radius = Mathf.Max(radius, (d - scanDir * along).magnitude);
        }
    }

    /// <summary>
    /// Extra range beyond the raw sweep. Noise moves the front by up to +-amplitude, and the real material only
    /// reaches full coverage blend width behind the solid front, so without them a ragged edge or a half-dithered
    /// band would still be visible at progress 0 / 1 (where the real materials pop back).
    /// </summary>
    float SweepPadding => edgePadding + edgeNoiseAmplitude + materialBlendWidth;

    static Vector3 BoundsCorner(Vector3 min, Vector3 max, int i)
    {
        return new Vector3((i & 1) == 0 ? min.x : max.x, (i & 2) == 0 ? min.y : max.y, (i & 4) == 0 ? min.z : max.z);
    }

    /// <summary>Rim of the scanning cone at a sweep progress: x = radius, y = position along the scan direction from the tip.</summary>
    Vector2 ConeRimAt(float sweep, float radius, float below, float above)
    {
        float grow = Mathf.Clamp(coneGrowEnd, 0.01f, 0.98f);
        float shrink = Mathf.Clamp(coneShrinkStart, grow + 0.01f, 0.99f);
        if (sweep < grow) return new Vector2(radius * sweep / grow, -below);
        if (sweep < shrink) return new Vector2(radius, Mathf.Lerp(-below, above, (sweep - grow) / (shrink - grow)));
        return new Vector2(radius * (1f - sweep) / (1f - shrink), above);
    }

    /// <summary>
    /// Shader state of the scanning cone: (cos, sin) of its opening angle and the offset. The offset goes from
    /// -padding to +padding: near the tip and the axis nothing is ever far from the cone's surface, so without it
    /// the edge glow would show there at 0 and the blend would not be finished at 1.
    /// </summary>
    Vector4 ConeAt(float sweep, float radius, float below, float above)
    {
        Vector2 rim = ConeRimAt(sweep, radius, below, above).normalized;
        return new Vector4(-rim.y, rim.x, Mathf.Lerp(-SweepPadding, SweepPadding, sweep), 0f);
    }

    Vector3 GetSphereCenter(Bounds b)
    {
        Vector3 c;
        switch (sphereCenter)
        {
            case HologramRevealSphereCenter.BoundsBottom: c = new Vector3(b.center.x, b.min.y, b.center.z); break;
            case HologramRevealSphereCenter.Pivot: c = transform.position; break;
            case HologramRevealSphereCenter.Transform:
                c = sphereCenterTransform != null ? sphereCenterTransform.position : b.center;
                break;
            default: c = b.center; break;
        }
        return c + transform.rotation * sphereCenterOffset;
    }

    void SetMode(Mode next)
    {
        if (mode == next) return;
        mode = next;

        // Editor: compile the transition variants synchronously so the first frames don't show
        // the cyan async-compile placeholder over the whole object.
        bool hold = next == Mode.Transition;
        if (hold != holdsCompileGuard) { holdsCompileGuard = hold; TransitionShaderCompileGuard.Hold(hold); }

        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            switch (next)
            {
                case Mode.Hidden:
                    slot.renderer.sharedMaterials = slot.originalMaterials;
                    slot.renderer.enabled = false;
                    slot.hologramObject.SetActive(false);
                    break;
                case Mode.Shown:
                    slot.renderer.sharedMaterials = slot.originalMaterials;
                    slot.renderer.enabled = true;
                    slot.hologramObject.SetActive(false);
                    break;
                case Mode.Transition:
                    slot.renderer.sharedMaterials = slot.revealMaterials;
                    break;
            }
        }
    }
    #endregion

#if UNITY_EDITOR
    #region GIZMOS
    // Scene-view guide for tuning range / center / noise:
    //   cyan = sweep start, white = sweep end (the raw range: bounds or Custom Range),
    //   faded copies = the actual start/end after Edge Padding + Edge Noise Amplitude + Material Blend Width,
    //   orange band (vertical) / shells (spherical) = how far the noise pushes the front around the start.
    void OnDrawGizmosSelected()
    {
        Bounds b;
        if (initialized) b = WorldBounds;
        else if (!TryMeasureBounds(out b)) return;

        GetSweep(b, false, out float rawStart, out float rawEnd, out float dir, out Vector4 center);
        GetSweep(b, true, out float padStart, out float padEnd, out _, out _);
        // Back to plain coordinates (height / radius).
        float from = rawStart * dir, to = rawEnd * dir;
        float padFrom = padStart * dir, padTo = padEnd * dir;

        var startColor = Color.cyan;
        var endColor = Color.white;
        var faded = new Color(1f, 1f, 1f, 0.35f);
        var noiseColor = new Color(1f, 0.6f, 0.1f, 0.6f);

        if (shape == HologramRevealShape.Cone)
        {
            // Tip (yellow), the cylinder the rim travels along, the cone when the circle is full size at the bottom
            // (cyan) and top (white), and while transitioning the current hologram scan (orange).
            GetCone(b, out Vector3 tip, out Vector3 scanDir, out float radius, out float below, out float above);
            Gizmos.color = Color.yellow;
            Gizmos.DrawSphere(tip, Mathf.Max(0.02f, b.extents.magnitude * 0.02f));
            Gizmos.DrawLine(tip - scanDir * below, tip + scanDir * above);
            DrawCone(tip, scanDir, -below, radius, startColor);
            DrawCone(tip, scanDir, above, radius, endColor);
            if (mode == Mode.Transition)
            {
                Vector2 rim = ConeRimAt(Mathf.Clamp01(Progress / hologramPhaseEnd), radius, below, above);
                DrawCone(tip, scanDir, rim.y, rim.x, noiseColor);
            }
        }
        else if (shape == HologramRevealShape.Spherical)
        {
            Vector3 c = center;
            Gizmos.color = Color.yellow;
            Gizmos.DrawSphere(c, Mathf.Max(0.02f, b.extents.magnitude * 0.02f));

            DrawShell(c, from, startColor);
            DrawShell(c, to, endColor);
            DrawShell(c, padFrom, startColor * faded);
            DrawShell(c, padTo, endColor * faded);
            if (edgeNoiseAmplitude > 0f)
            {
                DrawShell(c, from - edgeNoiseAmplitude, noiseColor);
                DrawShell(c, from + edgeNoiseAmplitude, noiseColor);
            }
        }
        else
        {
            var size = new Vector3(b.size.x, 0f, b.size.z);
            DrawPlane(b, from, size, startColor);
            DrawPlane(b, to, size, endColor);
            DrawPlane(b, padFrom, size, startColor * faded);
            DrawPlane(b, padTo, size, endColor * faded);
            if (edgeNoiseAmplitude > 0f)
            {
                Gizmos.color = noiseColor;
                Gizmos.DrawWireCube(new Vector3(b.center.x, from, b.center.z),
                    new Vector3(b.size.x, edgeNoiseAmplitude * 2f, b.size.z));
            }
        }
        Gizmos.color = new Color(1f, 1f, 1f, 0.25f);
        Gizmos.DrawWireCube(b.center, b.size);
    }

    static void DrawShell(Vector3 c, float radius, Color color)
    {
        if (radius <= 0f) return;
        Gizmos.color = color;
        Gizmos.DrawWireSphere(c, radius);
    }

    static void DrawCone(Vector3 tip, Vector3 axis, float height, float radius, Color color)
    {
        if (radius <= 0f) return;
        Gizmos.color = color;
        Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.99f ? Vector3.up : Vector3.right).normalized;
        Vector3 v = Vector3.Cross(axis, u);
        Vector3 baseCenter = tip + axis * height;
        const int segments = 32;
        Vector3 prev = baseCenter + u * radius;
        for (int i = 1; i <= segments; i++)
        {
            float a = i * (2f * Mathf.PI / segments);
            Vector3 p = baseCenter + (u * Mathf.Cos(a) + v * Mathf.Sin(a)) * radius;
            Gizmos.DrawLine(prev, p);
            prev = p;
        }
        Gizmos.DrawLine(tip, baseCenter + u * radius);
        Gizmos.DrawLine(tip, baseCenter - u * radius);
        Gizmos.DrawLine(tip, baseCenter + v * radius);
        Gizmos.DrawLine(tip, baseCenter - v * radius);
    }

    static void DrawPlane(Bounds b, float height, Vector3 size, Color color)
    {
        Gizmos.color = color;
        Gizmos.DrawWireCube(new Vector3(b.center.x, height, b.center.z), size);
    }

    bool TryMeasureBounds(out Bounds b)
    {
        b = default;
        bool any = false;
        foreach (var r in GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!any) { b = r.bounds; any = true; }
            else b.Encapsulate(r.bounds);
        }
        return any;
    }
    #endregion
#endif
}
