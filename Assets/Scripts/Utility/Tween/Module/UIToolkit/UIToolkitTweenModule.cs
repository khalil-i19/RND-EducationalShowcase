using Innoveam;
using System;
using UnityEngine;

/// <summary>
/// Tweens any float/int property of a UI Toolkit element (style.opacity, style.width, Slider.value, ...).
/// </summary>
[Serializable]
public class UIToolkitTweenModule : TweenModuleBase
{
    /// <summary>Where a tween end point gets its value, like UIAnimation's origin/destination.</summary>
    public enum ValueSource
    {
        Current, // value when the tween starts
        Initial, // value when the element was first seen by this module
        Value,   // the number typed below
    }

    public UIElementPropertySelector property = new UIElementPropertySelector();

    [LineSeparator]
    public ValueSource from = ValueSource.Current;
    [DrawIf(nameof(from), ValueSource.Value)]
    public float fromValue;

    [LineSeparator]
    public ValueSource to = ValueSource.Value;
    [DrawIf(nameof(to), ValueSource.Value)]
    public float toValue;

    // Runtime snapshots for the Current/Initial sources.
    [NonSerialized] object initialFor;   // element the initial value was read from
    [NonSerialized] float initialValue;
    [NonSerialized] bool hasStartValue;
    [NonSerialized] float startValue;

    public override void SetLogic()
    {
        logic = new UIToolkitTweenLogic();
    }

    protected override void OnTweenStarted()
    {
        hasStartValue = false;
        CaptureSnapshots();
    }

    /// <summary>Resolves both end points. Returns false while the element/property can't be found.</summary>
    public bool TryGetRange(out float fromResolved, out float toResolved)
    {
        fromResolved = toResolved = 0f;
        if (!CaptureSnapshots()) return false;

        fromResolved = Resolve(from, fromValue);
        toResolved = Resolve(to, toValue);
        return true;
    }

    float Resolve(ValueSource source, float value) => source switch
    {
        ValueSource.Current => startValue,
        ValueSource.Initial => initialValue,
        _ => value,
    };

    /// <summary>Reads the initial (once per element) and start (once per run) values if still missing.</summary>
    bool CaptureSnapshots()
    {
        var element = property.GetElement();
        if (element == null) return false;

        bool needsInitial = !ReferenceEquals(initialFor, element);
        if (!needsInitial && hasStartValue) return true;

        if (!property.TryGetValue(out float current)) return false;

        if (needsInitial)
        {
            initialFor = element;
            initialValue = current;
        }
        if (!hasStartValue)
        {
            hasStartValue = true;
            startValue = current;
        }
        return true;
    }
}
