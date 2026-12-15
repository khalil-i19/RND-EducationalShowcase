using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Takes a machine apart step by step and lays the parts on the ground; assembling is the same motion in reverse, and
/// either can be turned around halfway.
///
/// A step moves one or more transforms together: straight up until they clear whatever is still standing, sideways,
/// then down onto the ground. Only the sideways offset is authored. Heights come from the parts' world bounds when the
/// sequence starts, so pivots, scale and mesh contents don't matter.
///
/// While away from the machine the first part of each step is <see cref="InteractablePart.Detached"/>: one click
/// selects it. While parts are moving nothing can be hovered or selected. Nothing runs while the machine is at rest.
/// </summary>
[AddComponentMenu("Showcase/Machine/Disassembly Sequence")]
public class DisassemblySequence : MonoBehaviour
{
    [Serializable]
    public class Step
    {
        [Tooltip("Shown while this step is moving, e.g. \"HP cover\".")]
        public string label;
        [Tooltip("Moved together. The first one carries the InteractablePart the user picks.")]
        public Transform[] parts;
        [Tooltip("Where it is put down, relative to its place in the machine, in this object's axes (Y is ignored: it lands on the ground).")]
        public Vector3 groundOffset;
        [Tooltip("Turn while being carried (degrees, this object's axes), e.g. to lay a pipe flat.")]
        public Vector3 groundRotation;
        [Tooltip("Seconds after the previous step started.")]
        [Min(0f)] public float delay = 1f;
    }

    [Tooltip("The whole machine: its lowest point is the ground, and its fixed parts must be cleared when lifting.")]
    [SerializeField] Transform machine;
    [Tooltip("In the order they come off.")]
    [SerializeField] Step[] steps;
    [SerializeField, Min(0.1f)] float stepSeconds = 2f;
    [Tooltip("Gap kept above standing parts while carrying.")]
    [SerializeField, Min(0f)] float clearance = 0.3f;

    struct Move
    {
        public Transform target;
        public int step;
        public Vector3 from, to;
        public Quaternion fromRotation, toRotation;
        public float carryHeight;
    }

    Move[] moves;
    Vector3[] restPositions;      // local, captured once
    Quaternion[] restRotations;
    float[] startTimes;
    float duration;

    float time;
    int direction;
    int currentStep = -1;

    /// <summary>Another step started moving (label), or everything arrived (null).</summary>
    public event Action<string> StepChanged;
    /// <summary>Raised at either end. True = disassembled.</summary>
    public event Action<bool> Completed;

    public bool IsMoving => direction != 0;
    /// <summary>Everything is in place and still.</summary>
    public bool IsAssembled => direction == 0 && time <= 0f;
    /// <summary>World bounds of the machine with all parts on the ground. Valid once <see cref="Disassemble"/> was called.</summary>
    public Bounds SpreadBounds { get; private set; }

    #region PUBLIC
    public void Disassemble()
    {
        if (direction > 0 || steps == null || steps.Length == 0) return;
        if (time <= 0f) Plan();
        SetDirection(1);
    }

    public void Assemble()
    {
        if (time <= 0f || direction < 0) return;
        SetDirection(-1);
    }

    /// <summary>Freezes the parts where they are (e.g. while the machine fades out).</summary>
    public void Stop()
    {
        direction = 0;
        PartInteractionController.SetSuspended(this, false);
    }

    /// <summary>Everything back in the machine at once.</summary>
    public void ResetInstant()
    {
        Stop();
        time = 0f;
        currentStep = -1;
        SetDetached(false);
        if (restPositions == null) return;
        for (int i = 0; i < moves.Length; i++)
        {
            if (moves[i].target != null) moves[i].target.SetLocalPositionAndRotation(restPositions[i], restRotations[i]);
        }
    }
    #endregion

    #region PLAN
    void Awake()
    {
        int count = 0;
        if (steps == null) steps = Array.Empty<Step>();
        foreach (Step step in steps) count += step.parts.Length;

        moves = new Move[count];
        restPositions = new Vector3[count];
        restRotations = new Quaternion[count];
        startTimes = new float[steps.Length];

        int m = 0;
        for (int s = 0; s < steps.Length; s++)
        {
            startTimes[s] = s == 0 ? 0f : startTimes[s - 1] + steps[s].delay;
            duration = startTimes[s] + stepSeconds;
            foreach (Transform part in steps[s].parts)
            {
                moves[m].target = part;
                moves[m].step = s;
                if (part != null) part.GetLocalPositionAndRotation(out restPositions[m], out restRotations[m]);
                m++;
            }
        }
    }

    /// <summary>
    /// Measures the parts and works out where each goes. Runs once per disassembly. Allocates, so never call it per frame.
    /// </summary>
    void Plan()
    {
        // Start from where the parts are now (the rotor may have stopped at any angle), but measure and lay them down
        // as built: bounds of a turned part would be off.
        for (int i = 0; i < moves.Length; i++)
        {
            Transform part = moves[i].target;
            if (part == null) continue;
            part.GetPositionAndRotation(out moves[i].from, out moves[i].fromRotation);
            part.SetLocalPositionAndRotation(restPositions[i], restRotations[i]);
        }

        var moving = new HashSet<Transform>();
        for (int i = 0; i < moves.Length; i++) if (moves[i].target != null) moving.Add(moves[i].target);

        float ground = float.PositiveInfinity;
        float standing = float.NegativeInfinity;   // highest point of what is still in place, from the last step back
        Bounds spread = default;
        bool any = false;
        foreach (Renderer r in machine.GetComponentsInChildren<Renderer>(true))
        {
            if (!SceneViewController.TryGetWorldBounds(r, out Bounds b)) continue;
            ground = Mathf.Min(ground, b.min.y);
            if (IsInside(r.transform, moving)) continue;
            standing = Mathf.Max(standing, b.max.y);
            if (any) spread.Encapsulate(b);
            else { spread = b; any = true; }
        }

        for (int s = steps.Length - 1; s >= 0; s--)
        {
            if (!MeasureStep(s, out Bounds rest)) continue;
            float lift = Mathf.Max(standing + clearance - rest.min.y, clearance);
            standing = Mathf.Max(standing, rest.max.y);

            // Turn around the middle of the step, see how it lies, then move it over its spot and down to the ground.
            Quaternion turn = transform.rotation * Quaternion.Euler(steps[s].groundRotation) * Quaternion.Inverse(transform.rotation);
            for (int i = 0; i < moves.Length; i++)
            {
                Transform part = moves[i].target;
                if (moves[i].step != s || part == null) continue;
                part.SetPositionAndRotation(rest.center + turn * (part.position - rest.center), turn * part.rotation);
            }
            MeasureStep(s, out Bounds laid);
            Vector3 spot = rest.center + transform.rotation * steps[s].groundOffset;
            var shift = new Vector3(spot.x - laid.center.x, ground - laid.min.y, spot.z - laid.center.z);
            laid.center += shift;
            if (any) spread.Encapsulate(laid);
            else { spread = laid; any = true; }

            for (int i = 0; i < moves.Length; i++)
            {
                if (moves[i].step != s || moves[i].target == null) continue;
                moves[i].to = moves[i].target.position + shift;
                moves[i].toRotation = moves[i].target.rotation;
                moves[i].carryHeight = lift;
            }
        }
        SpreadBounds = spread;
        Apply();
    }

    static bool IsInside(Transform node, HashSet<Transform> set)
    {
        for (; node != null; node = node.parent) if (set.Contains(node)) return true;
        return false;
    }

    bool MeasureStep(int step, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        foreach (Transform part in steps[step].parts)
        {
            if (part == null) continue;
            foreach (Renderer r in part.GetComponentsInChildren<Renderer>(true))
            {
                if (!SceneViewController.TryGetWorldBounds(r, out Bounds b)) continue;
                if (any) bounds.Encapsulate(b);
                else { bounds = b; any = true; }
            }
        }
        return any;
    }
    #endregion

    #region PLAY
    void SetDirection(int value)
    {
        direction = value;
        currentStep = -1;
        SetDetached(true);
        PartInteractionController.SetSuspended(this, true);
    }

    void SetDetached(bool detached)
    {
        if (steps == null) return;
        foreach (Step step in steps)
        {
            if (step.parts.Length > 0 && step.parts[0] != null && step.parts[0].TryGetComponent(out InteractablePart part)) part.Detached = detached;
        }
    }

    static float Ease(float t, float from, float to) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, t));

    void Apply()
    {
        for (int i = 0; i < moves.Length; i++)
        {
            if (moves[i].target == null) continue;
            float t = Mathf.Clamp01((time - startTimes[moves[i].step]) / stepSeconds);

            // Up, across, down, slightly overlapping so it doesn't stop at the corners.
            float lift = Ease(t, 0f, 0.4f), across = Ease(t, 0.34f, 0.78f), lower = Ease(t, 0.72f, 1f);
            Vector3 position = Vector3.LerpUnclamped(moves[i].from, moves[i].to, across);
            position.y = Mathf.LerpUnclamped(moves[i].from.y + lift * moves[i].carryHeight, moves[i].to.y, lower);
            // The turn is finished before it goes down.
            moves[i].target.SetPositionAndRotation(position, Quaternion.Slerp(moves[i].fromRotation, moves[i].toRotation, across));
        }
    }

    void OnEnable() => PartInteractionController.SetSuspended(this, IsMoving);
    void OnDisable() => PartInteractionController.SetSuspended(this, false);

    void Update()
    {
        if (direction == 0) return;

        time = Mathf.Clamp(time + direction * Time.deltaTime, 0f, duration);
        Apply();

        bool done = direction > 0 ? time >= duration : time <= 0f;
        if (done)
        {
            bool disassembled = direction > 0;
            Stop();
            currentStep = -1;
            if (!disassembled) SetDetached(false);
            StepChanged?.Invoke(null);
            Completed?.Invoke(disassembled);
            return;
        }

        int step = FindStep();
        if (step == currentStep) return;
        currentStep = step;
        StepChanged?.Invoke(steps[step].label);
    }

    /// <summary>The step that set off last, seen in the direction of play.</summary>
    int FindStep()
    {
        if (direction > 0)
        {
            for (int s = steps.Length - 1; s > 0; s--) if (time >= startTimes[s]) return s;
            return 0;
        }
        for (int s = 0; s < steps.Length - 1; s++) if (time <= startTimes[s] + stepSeconds) return s;
        return steps.Length - 1;
    }
    #endregion
}
