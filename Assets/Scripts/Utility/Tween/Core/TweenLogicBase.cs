using UnityEngine;

public abstract class TweenLogicBase
{
    //TODO
    // [ ] Cukup module aja
    // Non-generic on purpose: a generic virtual method needs runtime lookup under IL2CPP, and T was always TweenModuleBase.
    public abstract void OnTweenUpdate(float durationPassed, float duration, TweenPlaybackMode playbackMode, TweenEaseType easeType, TweenModuleBase module);
}
