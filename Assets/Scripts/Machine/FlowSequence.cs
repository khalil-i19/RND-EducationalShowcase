using System;
using UnityEngine;

/// <summary>
/// Sends a flow through a chain of <see cref="FlowPath"/>s: it fills one stage after the other at a steady speed, and
/// when stopped the last of it runs out the same way. Paths in one stage fill together (a flow that splits).
/// The path objects are only active while there is something in them, so an idle machine draws nothing.
/// Needs materials that read the span (Showcase/SteamFlow, Showcase/SteamPuffs).
/// </summary>
[AddComponentMenu("Showcase/Machine/Flow Sequence")]
public class FlowSequence : MonoBehaviour
{
    [Serializable]
    public class Stage
    {
        public FlowPath[] paths;
    }

    [SerializeField] Stage[] stages;
    [Tooltip("Speed of the front, in units per second.")]
    [SerializeField, Min(0.01f)] float frontSpeed = 3f;
    [Tooltip("The same when running out after a stop. Faster, because nothing can be taken apart before it is empty.")]
    [SerializeField, Min(0.01f)] float drainSpeed = 7f;

    // Extra distance for the soft ends to leave the last path (shaders fade over less than this).
    const float Margin = 1f;

    float[] starts, lengths;
    float total;
    float head, tail;
    bool wanted, running;

    /// <summary>Nothing flows and nothing is left in the paths.</summary>
    public bool IsEmpty => !running;
    /// <summary>The front has reached the end of the last stage.</summary>
    public bool IsFull => running && wanted && head >= total;

    public void Flow(bool on)
    {
        wanted = on;
        if (on && !running) Begin();
    }

    public void ResetInstant()
    {
        wanted = false;
        running = false;
        SetActive(false);
    }

    void Begin()
    {
        if (stages == null || stages.Length == 0) return;
        running = true;
        head = 0f;
        tail = -Margin;
        // Activates the paths first: their baked lengths are valid from then on.
        SetActive(true);
        Measure();
        Apply();
    }

    void Measure()
    {
        if (starts == null || starts.Length != stages.Length)
        {
            starts = new float[stages.Length];
            lengths = new float[stages.Length];
        }
        total = 0f;
        for (int i = 0; i < stages.Length; i++)
        {
            starts[i] = total;
            lengths[i] = 0.01f;
            foreach (FlowPath path in stages[i].paths)
            {
                if (path != null) lengths[i] = Mathf.Max(lengths[i], path.Lookup.Length * path.transform.lossyScale.x);
            }
            total += lengths[i];
        }
    }

    void Apply()
    {
        for (int i = 0; i < stages.Length; i++)
        {
            var span = new Vector2((tail - starts[i]) / lengths[i], (head - starts[i]) / lengths[i]);
            FlowPath[] paths = stages[i].paths;
            for (int p = 0; p < paths.Length; p++)
            {
                if (paths[p] != null) paths[p].Span = span;
            }
        }
    }

    void SetActive(bool active)
    {
        if (stages == null) return;
        for (int i = 0; i < stages.Length; i++)
        {
            FlowPath[] paths = stages[i].paths;
            for (int p = 0; p < paths.Length; p++)
            {
                if (paths[p] != null) paths[p].gameObject.SetActive(active);
            }
        }
    }

    void Update()
    {
        if (!running) return;

        float end = total + Margin;
        // Once it started to run out it finishes, even if the flow is wanted again: that starts with a new front.
        bool draining = !wanted || tail > -Margin;
        float step = (draining ? drainSpeed : frontSpeed) * Time.deltaTime;
        float newHead = Mathf.Min(head + step, end);
        float newTail = draining ? tail + step : tail;
        if (newHead == head && newTail == tail) return;   // steady: the shaders do the rest

        head = newHead;
        tail = newTail;
        if (tail < end)
        {
            Apply();
            return;
        }

        running = false;
        if (wanted) Begin();
        else SetActive(false);
    }
}
