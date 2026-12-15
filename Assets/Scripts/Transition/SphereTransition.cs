using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Drives the global sphere used by <see cref="SphereTransitionFeature"/> / Showcase/SphereTransitionHologram.
/// Nothing is set up per object: every opaque renderer on the feature's layer mask takes part, whatever
/// its mesh, hierarchy or material.
///
/// <see cref="ToHologram"/>: a hologram sphere grows from <see cref="origin"/> until it covers everything.
/// <see cref="ToReal"/>: the real materials grow back from <see cref="origin"/> (hologram stays outside the sphere).
/// Both always expand outwards. Only one SphereTransition drives the globals at a time (the last one used).
/// </summary>
[DisallowMultipleComponent]
public class SphereTransition : MonoBehaviour
{
    [Header("Shape")]
    [Tooltip("Sphere center. Defaults to this transform.")]
    [SerializeField] Transform origin;
    [Tooltip("Optional: renderers under this root define how far the sphere must grow. Measured when a transition starts.")]
    [SerializeField] Transform reachRoot;
    [Tooltip("Final radius when no Reach Root is set.")]
    [SerializeField, Min(0f)] float manualMaxRadius = 50f;
    [Tooltip("Added to the final radius. Keep >= the material's Edge Width + Edge Noise Amplitude so the edge fully leaves the environment.")]
    [SerializeField, Min(0f)] float radiusPadding = 1.5f;

    [Header("Timing")]
    [SerializeField, Min(0.01f)] float duration = 3f;
    [SerializeField] AnimationCurve easing = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    [Header("State")]
    [SerializeField] bool startAsHologram;

    public UnityEvent OnHologramComplete;
    public UnityEvent OnRealComplete;

    static readonly int SphereId = Shader.PropertyToID("_SphereTransition");
    static readonly int InvertId = Shader.PropertyToID("_SphereTransitionInvert");

    static SphereTransition current;

    /// <summary>True while any part of the environment is drawn as a hologram (the renderer feature only runs then).</summary>
    public static bool HologramVisible => current != null && current.hologramVisible;

    /// <summary>True when the scene is (or is becoming) the hologram.</summary>
    public bool TargetIsHologram => playSign >= 0 ? hologramInside : !hologramInside;
    public bool IsPlaying => playSign != 0;

    readonly List<Renderer> rendererBuffer = new List<Renderer>();
    float maxRadius;
    bool hologramInside;     // shader mode: hologram inside the sphere (true) or outside it (false)
    float linearTime = 1f;   // 0..1 along the current expansion (un-eased)
    float appliedT = 1f;     // eased value last pushed
    int playSign;            // +1 expanding, -1 shrinking back (a reversal mid-way), 0 idle
    bool hologramVisible;
    bool holdsCompileGuard;   // see TransitionShaderCompileGuard

    #region PUBLIC
    /// <summary>Hologram grows outward from the origin and replaces the real materials.</summary>
    public void ToHologram() => Begin(true);

    /// <summary>Real materials grow outward from the origin and replace the hologram.</summary>
    public void ToReal() => Begin(false);

    public void SetHologramInstant(bool hologram)
    {
        playSign = 0;
        hologramInside = hologram;
        linearTime = 1f;
        Apply(1f);
    }

    /// <summary>Drive the expansion externally (e.g. from a tween). 0 = not started, 1 = complete. Stops playback.</summary>
    public void SetProgress(float progress, bool toHologram)
    {
        if (toHologram != hologramInside || current != this) { hologramInside = toHologram; RecalculateReach(); }
        playSign = 0;
        linearTime = Mathf.Clamp01(progress);
        Apply(linearTime);
    }

    /// <summary>Re-measure how far the sphere must grow (call after the environment changed mid-transition).</summary>
    public void RecalculateReach()
    {
        Vector3 c = Center;
        float reach = manualMaxRadius;

        if (reachRoot != null)
        {
            reachRoot.GetComponentsInChildren(false, rendererBuffer);
            bool any = false;
            float farthestSq = 0f;
            for (int i = 0; i < rendererBuffer.Count; i++)
            {
                var r = rendererBuffer[i];
                if (!r.enabled) continue;
                any = true;
                // Farthest corner of the AABB from the center.
                Bounds b = r.bounds;
                Vector3 d = Vector3.Max(b.max - c, c - b.min);
                farthestSq = Mathf.Max(farthestSq, d.sqrMagnitude);
            }
            rendererBuffer.Clear();
            if (any) reach = Mathf.Sqrt(farthestSq);
        }

        maxRadius = reach + radiusPadding;
    }
    #endregion

    #region UNITY
    void Awake()
    {
        if (origin == null) origin = transform;
    }

    void OnEnable()
    {
        RecalculateReach();
        SetHologramInstant(startAsHologram);
    }

    void OnDisable()
    {
        // Back to plain rendering: the feature stops drawing as soon as nothing drives it.
        if (current == this) current = null;
        hologramVisible = false;
        SetCompileGuard(false);
        playSign = 0;
    }

    void Update()
    {
        if (playSign != 0)
        {
            linearTime += playSign * Time.deltaTime / duration;
            if (linearTime >= 1f || linearTime <= 0f)
            {
                // Settle into the equivalent rest state: full sphere of the goal state.
                bool goal = TargetIsHologram;
                playSign = 0;
                hologramInside = goal;
                linearTime = 1f;
                Apply(1f);
                if (goal) OnHologramComplete?.Invoke();
                else OnRealComplete?.Invoke();
                return;
            }
            Apply(easing != null ? easing.Evaluate(linearTime) : linearTime);
        }
        else if (hologramVisible && current == this)
        {
            // Keep following a moving origin while partly / fully holographic.
            PushGlobals(appliedT);
        }
    }
    #endregion

    #region INTERNAL
    Vector3 Center => origin != null ? origin.position : transform.position;

    void Begin(bool toHologram)
    {
        if (!isActiveAndEnabled) { Debug.LogWarning($"[SphereTransition] '{name}' is disabled.", this); return; }

        if (current == this)
        {
            // Mid-way (playing or left there by SetProgress): continue or reverse from where it is.
            if (playSign != 0 || linearTime < 1f)
            {
                playSign = toHologram == hologramInside ? 1 : -1;
                return;
            }
            if (toHologram == hologramInside) return;   // already there
        }

        hologramInside = toHologram;
        RecalculateReach();
        linearTime = 0f;
        playSign = 1;
        Apply(0f);
    }

    /// <param name="t">Eased expansion 0..1 of the sphere carrying the target state.</param>
    void Apply(float t)
    {
        current = this;
        appliedT = t;
        // Hologram inside a growing sphere, or real inside it with the hologram outside.
        hologramVisible = hologramInside ? t > 0f : t < 1f;
        // Editor: while the front is moving, compile variants synchronously (no cyan placeholder flash).
        SetCompileGuard(hologramVisible && t < 1f);
        PushGlobals(t);
    }

    void SetCompileGuard(bool hold)
    {
        if (hold == holdsCompileGuard) return;
        holdsCompileGuard = hold;
        TransitionShaderCompileGuard.Hold(hold);
    }

    void PushGlobals(float t)
    {
        Vector3 c = Center;
        Shader.SetGlobalVector(SphereId, new Vector4(c.x, c.y, c.z, maxRadius * t));
        Shader.SetGlobalFloat(InvertId, hologramInside ? 0f : 1f);
    }
    #endregion

#if UNITY_EDITOR
    #region GIZMOS
    // Yellow dot = origin, white shell = final radius (reach + padding), cyan shell = current front (play mode).
    void OnDrawGizmosSelected()
    {
        // In edit mode measure on the fly; in play mode keep the radius the running transition uses.
        if (!Application.isPlaying) RecalculateReach();

        Vector3 c = Center;
        Gizmos.color = Color.yellow;
        Gizmos.DrawSphere(c, Mathf.Max(0.05f, maxRadius * 0.01f));
        Gizmos.color = Color.white;
        if (maxRadius > 0f) Gizmos.DrawWireSphere(c, maxRadius);

        if (Application.isPlaying && hologramVisible && current == this && appliedT > 0f && appliedT < 1f)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(c, maxRadius * appliedT);
        }
    }
    #endregion
#endif
}
