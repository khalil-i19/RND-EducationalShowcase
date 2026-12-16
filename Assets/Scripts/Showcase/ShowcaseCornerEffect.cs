using UnityEngine;

/// <summary>
/// Every <see cref="interval"/> seconds, emits a corner bracket at each of the four bottom corners of the opened
/// object's world bounding box. The brackets lie flat in world space, so together they read as a frame that drops away
/// below the object while it fades out. Tools > Showcase > Add Corner Effect creates it.
///
/// The look (lifetime, colour, fade, how the fall slows down) is set on the ParticleSystem; its own emission stays off.
/// WebGL: 4 particles per pulse in one draw call; bounds are measured once per opening and nothing is allocated.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(ParticleSystem))]
public class ShowcaseCornerEffect : ShowcaseEffect
{
    const float RetryDelay = 0.5f;
    const int CurveSamples = 32;

    [Tooltip("Seconds between two pulses. Keep it above the particle lifetime so only one set of brackets shows at a time.")]
    [SerializeField, Min(0.1f)] float interval = 4f;
    [Tooltip("Gap between the bounding box and the brackets, in world units, outwards at each corner.")]
    [SerializeField, Min(0f)] float distance = 0.5f;
    [Tooltip("How far below the bounding box the brackets drop while they fade out, in world units.")]
    [SerializeField, Min(0f)] float drop = 2f;
    [Tooltip("Bracket size, as a fraction of the frame's shorter side.")]
    [SerializeField, Range(0.05f, 0.5f)] float size = 0.45f;

    ParticleSystem particles;
    float nextPulse;

    #region PRIVATE
    protected override void OnTargetChanged()
    {
        particles.Clear();
        nextPulse = 0f;
    }

    protected override void OnTargetHidden() => particles.Clear();

    bool Pulse()
    {
        if (!TryGetBounds(out Bounds bounds)) return false;

        Vector3 min = bounds.min;
        Vector3 max = bounds.max;
        float left = min.x - distance, right = max.x + distance;
        float back = min.z - distance, front = max.z + distance;
        float bottom = min.y;

        float bracketSize = Mathf.Min(right - left, front - back) * size;
        float half = bracketSize * 0.5f;

        float lifetime = particles.main.startLifetime.constant;
        float speed = drop / Mathf.Max(lifetime * AverageSpeedModifier(), 0.0001f);

        // Seen from above with +Z up, the texture is a top left corner; particles rotate clockwise.
        Emit(new Vector3(left + half, bottom, front - half), speed, 0f, bracketSize);
        Emit(new Vector3(right - half, bottom, front - half), speed, 90f, bracketSize);
        Emit(new Vector3(right - half, bottom, back + half), speed, 180f, bracketSize);
        Emit(new Vector3(left + half, bottom, back + half), speed, 270f, bracketSize);
        return true;
    }

    void Emit(Vector3 position, float speed, float rotation, float bracketSize)
    {
        var emit = new ParticleSystem.EmitParams
        {
            position = position,
            velocity = Vector3.down * speed,
            rotation = rotation,
            startSize = bracketSize
        };
        particles.Emit(emit, 1);
    }

    /// <summary>Mean of the speed modifier curve, so the brackets fall exactly the drop whatever its shape.</summary>
    float AverageSpeedModifier()
    {
        ParticleSystem.VelocityOverLifetimeModule module = particles.velocityOverLifetime;
        if (!module.enabled) return 1f;
        ParticleSystem.MinMaxCurve curve = module.speedModifier;
        float sum = 0f;
        for (int i = 0; i < CurveSamples; i++) sum += curve.Evaluate((i + 0.5f) / CurveSamples);
        return sum / CurveSamples;
    }
    #endregion

    #region UNITY
    void Awake()
    {
        particles = GetComponent<ParticleSystem>();
    }

    void Update()
    {
        if (Time.time < nextPulse || !IsTargetShown) return;
        nextPulse = Time.time + (Pulse() ? interval : RetryDelay);
    }
    #endregion
}
