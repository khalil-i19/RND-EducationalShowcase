using UnityEngine;

/// <summary>Ready-made mouth shapes for <see cref="PseudoAvatarFace.SetMouth(MouthShape)"/>.</summary>
public enum MouthShape { Closed, Smile, A, I, U, E, O }

/// <summary>
/// Blinks and moves the mouth of the pseudo-3D avatar through the model's blend shapes. Works alongside
/// <see cref="PseudoAvatarHead"/>: the two drive different shapes, so any expression goes with any head pose.
/// </summary>
[AddComponentMenu("Showcase/Avatar/Pseudo Avatar Face")]
[DisallowMultipleComponent]
public class PseudoAvatarFace : MonoBehaviour
{
    const float CloseTime = 0.07f, ShutTime = 0.04f, OpenTime = 0.13f;
    const float BlinkTime = CloseTime + ShutTime + OpenTime;

    [Header("Eyes")]
    [Tooltip("How far the character's left eye is open when not blinking.")]
    [SerializeField, Range(0f, 1f)] float leftEyeOpen = 1f;
    [Tooltip("How far the character's right eye is open when not blinking.")]
    [SerializeField, Range(0f, 1f)] float rightEyeOpen = 1f;
    [SerializeField] bool autoBlink = true;
    [Tooltip("Shortest and longest wait between automatic blinks, in seconds.")]
    [SerializeField] Vector2 blinkInterval = new Vector2(2f, 5.5f);
    [Tooltip("Chance that an automatic blink is followed straight away by a second one.")]
    [SerializeField, Range(0f, 1f)] float doubleBlinkChance = 0.15f;

    [Header("Mouth")]
    [Tooltip("0 = closed smile, 0.5 = the open smile as drawn, 1 = wide open.")]
    [SerializeField, Range(0f, 1f)] float mouthOpen = 0.5f;
    [Tooltip("-1 = round (O, U), 0 = neutral, 1 = stretched wide (I, E). No effect while closed.")]
    [SerializeField, Range(-1f, 1f)] float mouthForm;
    [Tooltip("Seconds to ease towards a new mouth shape. 0 = immediately.")]
    [SerializeField, Min(0f)] float mouthSmoothTime = 0.05f;
    [Tooltip("Makes up speech-like mouth movement. Not synced to any sound.")]
    [SerializeField] bool talking;

    [Header("Rig")]
    [SerializeField] SkinnedMeshRenderer body;

    int blinkLeft, blinkRight, closed, open, round, wide;
    float nextBlink, blinkClock = BlinkTime;
    float currentOpen, currentForm, openVelocity, formVelocity;
    float nextSyllable, talkOpen, talkForm;

    public bool AutoBlink { get => autoBlink; set => autoBlink = value; }

    /// <summary>Turns made-up speech movement on or off. When off, the mouth returns to its set shape.</summary>
    public bool Talking { get => talking; set => talking = value; }

    /// <summary>Blinks once now. Ignored while a blink is already running.</summary>
    public void Blink()
    {
        if (blinkClock >= BlinkTime) blinkClock = 0f;
    }

    /// <summary>Resting eye openness, 0 (shut) to 1 (open). Blinks play on top.</summary>
    public void SetEyesOpen(float left, float right)
    {
        leftEyeOpen = Clean(left, 0f, 1f, 1f);
        rightEyeOpen = Clean(right, 0f, 1f, 1f);
    }

    /// <summary>Mouth openness (0 to 1, 0.5 = as drawn) and form (-1 round to 1 wide). Safe to call every frame.</summary>
    public void SetMouth(float openness, float form = 0f)
    {
        mouthOpen = Clean(openness, 0f, 1f, 0f);
        mouthForm = Clean(form, -1f, 1f, 0f);
    }

    public void SetMouth(MouthShape shape)
    {
        switch (shape)
        {
            case MouthShape.Closed: SetMouth(0f); break;
            case MouthShape.Smile: SetMouth(0.5f); break;
            case MouthShape.A: SetMouth(1f); break;
            case MouthShape.I: SetMouth(0.3f, 1f); break;
            case MouthShape.U: SetMouth(0.35f, -1f); break;
            case MouthShape.E: SetMouth(0.5f, 0.8f); break;
            case MouthShape.O: SetMouth(0.75f, -1f); break;
        }
    }

    static float Clean(float value, float min, float max, float fallback) =>
        float.IsNaN(value) ? fallback : Mathf.Clamp(value, min, max);

    void Awake()
    {
        Mesh mesh = body != null ? body.sharedMesh : null;
        if (mesh != null)
        {
            blinkLeft = mesh.GetBlendShapeIndex("Blink_L");
            blinkRight = mesh.GetBlendShapeIndex("Blink_R");
            closed = mesh.GetBlendShapeIndex("MouthClosed");
            open = mesh.GetBlendShapeIndex("MouthOpen");
            round = mesh.GetBlendShapeIndex("MouthRound");
            wide = mesh.GetBlendShapeIndex("MouthWide");
        }
        if (mesh == null || Mathf.Min(blinkLeft, blinkRight, closed) < 0 || Mathf.Min(open, round, wide) < 0)
        {
            Debug.LogWarning($"{nameof(PseudoAvatarFace)} on '{name}' needs a model with the Blink and Mouth blend shapes.", this);
            enabled = false;
        }
    }

    void OnEnable()
    {
        if (body == null || body.sharedMesh == null) return;
        blinkClock = BlinkTime;
        nextBlink = RandomWait();
        nextSyllable = 0f;
        openVelocity = formVelocity = 0f;
        currentOpen = mouthOpen;
        currentForm = mouthForm;
    }

    float RandomWait() => Mathf.Max(0.1f, Random.Range(blinkInterval.x, blinkInterval.y));

    void LateUpdate() => Tick(Time.deltaTime);

    void Tick(float deltaTime)
    {
        TickBlink(deltaTime);
        TickMouth(deltaTime);
    }

    void TickBlink(float deltaTime)
    {
        if (blinkClock < BlinkTime) blinkClock += deltaTime;
        else if (autoBlink && (nextBlink -= deltaTime) <= 0f)
        {
            blinkClock = 0f;
            nextBlink = Random.value < doubleBlinkChance ? 0.08f : RandomWait();
        }

        float shut;
        if (blinkClock < CloseTime) shut = blinkClock / CloseTime;
        else if (blinkClock < CloseTime + ShutTime) shut = 1f;
        else shut = Mathf.Clamp01((BlinkTime - blinkClock) / OpenTime);
        shut = Mathf.SmoothStep(0f, 1f, shut);

        Set(blinkLeft, 1f - leftEyeOpen * (1f - shut));
        Set(blinkRight, 1f - rightEyeOpen * (1f - shut));
    }

    void TickMouth(float deltaTime)
    {
        float targetOpen = mouthOpen, targetForm = mouthForm;
        if (talking)
        {
            if ((nextSyllable -= deltaTime) <= 0f)
            {
                // Close between syllables now and then, the way B, M and P do.
                bool pause = Random.value < 0.25f;
                talkOpen = pause ? 0f : Random.Range(0.25f, 0.85f);
                talkForm = pause ? 0f : Random.Range(-0.8f, 0.6f);
                nextSyllable = Random.Range(0.08f, 0.17f);
            }
            targetOpen = talkOpen;
            targetForm = talkForm;
        }

        if (mouthSmoothTime <= 0f)
        {
            currentOpen = targetOpen;
            currentForm = targetForm;
        }
        else if (deltaTime > 0f)
        {
            currentOpen = Mathf.SmoothDamp(currentOpen, targetOpen, ref openVelocity, mouthSmoothTime, Mathf.Infinity, deltaTime);
            currentForm = Mathf.SmoothDamp(currentForm, targetForm, ref formVelocity, mouthSmoothTime, Mathf.Infinity, deltaTime);
        }

        // The weights never add up to more than 1, so mixed shapes stay between the drawn ones.
        float o = Mathf.Clamp01(currentOpen), f = Mathf.Clamp(currentForm, -1f, 1f);
        float shut = Mathf.Clamp01(1f - 2f * o);
        float formed = (1f - shut) * Mathf.Abs(f);
        Set(closed, shut);
        Set(round, f < 0f ? formed : 0f);
        Set(wide, f > 0f ? formed : 0f);
        Set(open, Mathf.Clamp01(2f * o - 1f) * (1f - Mathf.Abs(f)));
    }

    void Set(int shape, float weight)
    {
        weight *= 100f;
        // An unchanged pose must not make the mesh re-skin.
        if (!Mathf.Approximately(body.GetBlendShapeWeight(shape), weight)) body.SetBlendShapeWeight(shape, weight);
    }

#if UNITY_EDITOR
    void Reset() => body = GetComponentInChildren<SkinnedMeshRenderer>(true);

    void OnValidate()
    {
        blinkInterval.x = Mathf.Max(0.1f, blinkInterval.x);
        blinkInterval.y = Mathf.Max(blinkInterval.x, blinkInterval.y);
    }
#endif
}
