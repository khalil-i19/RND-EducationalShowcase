using Innoveam;
using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Scripting;

//TODO
// [ ] Redundant logic set

[System.Serializable]
public enum TweenPlaybackMode
{
    Once,
    Loop,
    PingPong,
}

[System.Serializable]
public enum TweenEaseType
{
    Linear,
    EaseIn,
    EaseOut,
    EaseInOut,
    Custom,
}

// Modules only exist as [SerializeReference] data, so keep every subclass through code stripping.
[RequireDerived]
[System.Serializable]
public abstract class TweenModuleBase
{
    // Each module declares its own target (a GameObject, a UI Toolkit element selector, ...).
    public float duration;
    public TweenPlaybackMode playbackMode;
    public TweenEaseType easeType;
    protected TweenLogicBase logic;

    public UnityEvent OnTweenBegin;
    public UnityEvent OnTweenComplete;

    public float durationPassed { get; private set; }
    bool hasStarted = false;
    bool hasCompleted = false;
    bool reversing = false;

    public void Reset()
    {
        durationPassed = 0f;
        hasStarted = false;
        hasCompleted = false;
        reversing = false;

        if (logic == null) SetLogic();
        logic.OnTweenUpdate(durationPassed, duration, playbackMode, easeType, this);
        
        OnTweenBegin?.Invoke();
    }

    public void Complete()
    {
        durationPassed = duration;
        hasStarted = true;
        hasCompleted = true;

        if (logic == null) SetLogic();
        logic.OnTweenUpdate(durationPassed, duration, playbackMode, easeType, this);
        
        OnTweenComplete?.Invoke();
    }

    public abstract void SetLogic();

    /// <summary>Called once when the tween starts playing (again after Reset), before its first update.</summary>
    protected virtual void OnTweenStarted() { }

    public virtual void OnTweenUpdate()
    {
        // Finished (Once reached its end, or Complete() was called): stay put until Reset().
        if (hasCompleted) return;
        if (logic == null) SetLogic();

        if (hasStarted == false)
        {
            hasStarted = true;
            OnTweenStarted();
            OnTweenBegin?.Invoke();
        }

        logic.OnTweenUpdate(durationPassed, duration, playbackMode, easeType, this);

        if (playbackMode == TweenPlaybackMode.Once)
        {
            durationPassed += Time.deltaTime;
            if (durationPassed >= duration)
            {
                durationPassed = duration;
                hasCompleted = true;

                // Draw the exact end value before announcing completion (fires once).
                logic.OnTweenUpdate(durationPassed, duration, playbackMode, easeType, this);
                OnTweenComplete?.Invoke();
            }
        }
        else if (playbackMode == TweenPlaybackMode.Loop)
        {
            durationPassed += Time.deltaTime;
            if (durationPassed > duration)
            {
                durationPassed = 0f;
            }
        }
        else if (playbackMode == TweenPlaybackMode.PingPong)
        {
            if (!reversing)
            {
                durationPassed += Time.deltaTime;
                if (durationPassed > duration)
                {
                    durationPassed = duration;
                    reversing = true;
                }
            }
            else
            {
                durationPassed -= Time.deltaTime;
                if (durationPassed < 0f)
                {
                    durationPassed = 0f;
                    reversing = false;
                }
            }
        }
    }
}
