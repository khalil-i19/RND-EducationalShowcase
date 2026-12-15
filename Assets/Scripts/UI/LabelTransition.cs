using System;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Changes a label's text in place: the old text fades out, the new one fades in, and the label's box glides from the
/// old size to the new one, so everything laid out around it moves along smoothly. Only the text fades; a background
/// (e.g. a badge) stays. Setting the text it already has does nothing.
///
/// Can be interrupted at any moment by another <see cref="Set"/> or <see cref="SetImmediate"/>. Inline styles are
/// cleared at the end. Ticks only while changing; no per-frame allocations.
/// </summary>
public class LabelTransition
{
    // Seconds.
    const float FadeOutDuration = 0.1f;
    const float ResizeDuration = 0.25f;
    const float FadeInDelay = 0.08f;
    const float FadeInDuration = 0.2f;
    const float InDuration = FadeInDelay + FadeInDuration;
    const float MaxStep = 1f / 20f;

    enum Phase { Idle, Out, In }

    readonly Label label;
    readonly Action onSwap;
    readonly IVisualElementScheduledItem ticker;

    Phase phase;
    string target;
    Color color;        // from USS
    float alpha = 1f;   // of the text, 0-1
    float time;         // in the In phase

    bool measuring, resizeWidth, resizeHeight;
    Vector2 oldSize, newSize;

    /// <param name="onSwap">Optional: runs whenever the new text is put in, while the text is invisible (or right away
    /// for <see cref="SetImmediate"/>). For changes that belong with the text, like a USS class.</param>
    public LabelTransition(Label label, Action onSwap = null)
    {
        this.label = label;
        this.onSwap = onSwap;
        target = label.text;
        ticker = label.schedule.Execute(Tick).Every(0);
        ticker.Pause();
        label.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
    }

    #region PUBLIC
    public void Set(string text)
    {
        if (text == target) return;
        target = text;

        if (phase == Phase.Idle)
        {
            color = label.resolvedStyle.color;
            alpha = 1f;
        }
        phase = Phase.Out;
        ticker.Resume();
    }

    public void SetImmediate(string text)
    {
        target = text;
        Swap();
        Finish();
    }
    #endregion

    #region PRIVATE
    void Tick()
    {
        float step = Mathf.Min(Time.unscaledDeltaTime, MaxStep);

        if (phase == Phase.Out)
        {
            alpha -= step / FadeOutDuration;
            if (alpha <= 0f)
            {
                alpha = 0f;
                oldSize = label.layout.size;
                ClearSize();
                Swap();
                // The new natural size arrives in OnGeometryChanged, before anything is drawn.
                measuring = true;
                phase = Phase.In;
                time = 0f;
            }
            ApplyColor();
            return;
        }

        if (phase != Phase.In) return;

        measuring = false;   // no event since the swap: same size
        time += step;
        alpha = Mathf.Clamp01((time - FadeInDelay) / FadeInDuration);
        ApplyColor();
        ApplySize(Mathf.Clamp01(time / ResizeDuration));
        if (time >= InDuration) Finish();
    }

    void Swap()
    {
        label.text = target;
        onSwap?.Invoke();
    }

    void OnGeometryChanged(GeometryChangedEvent evt)
    {
        if (!measuring) return;
        measuring = false;

        newSize = evt.newRect.size;
        resizeWidth = Mathf.Abs(newSize.x - oldSize.x) > 0.5f;
        resizeHeight = Mathf.Abs(newSize.y - oldSize.y) > 0.5f;
        ApplySize(0f);
    }

    void ApplySize(float t)
    {
        t = 1f - (1f - t) * (1f - t);
        if (resizeWidth) label.style.width = Mathf.Lerp(oldSize.x, newSize.x, t);
        if (resizeHeight) label.style.height = Mathf.Lerp(oldSize.y, newSize.y, t);
    }

    void ApplyColor()
    {
        Color c = color;
        c.a *= alpha;
        label.style.color = c;
    }

    void ClearSize()
    {
        resizeWidth = resizeHeight = false;
        label.style.width = StyleKeyword.Null;
        label.style.height = StyleKeyword.Null;
    }

    void Finish()
    {
        phase = Phase.Idle;
        measuring = false;
        alpha = 1f;
        ClearSize();
        label.style.color = StyleKeyword.Null;
        ticker.Pause();
    }
    #endregion
}
