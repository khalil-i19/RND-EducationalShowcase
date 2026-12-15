using UnityEngine;

public class UIToolkitTweenLogic : TweenLogicBase
{
    public override void OnTweenUpdate(float durationPassed, float duration, TweenPlaybackMode playbackMode, TweenEaseType easeType, TweenModuleBase module)
    {
        if (!(module is UIToolkitTweenModule uiModule)) return;
        if (!uiModule.TryGetRange(out float from, out float to)) return;

        float t = duration > 0f ? Mathf.Clamp01(durationPassed / duration) : 1f;

        // Ease time first, then map it onto from -> to.
        switch (easeType)
        {
            case TweenEaseType.Linear:
                break;
            case TweenEaseType.EaseIn:
                t = t * t;
                break;
            case TweenEaseType.EaseOut:
                t = 1f - (1f - t) * (1f - t);
                break;
            case TweenEaseType.EaseInOut:
                t = t < 0.5f ? 2f * t * t : 1f - Mathf.Pow(-2f * t + 2f, 2f) / 2f;
                break;
            case TweenEaseType.Custom:
                // Not implemented yet: leave the property untouched.
                return;
        }

        uiModule.property.TrySetValue(Mathf.LerpUnclamped(from, to, t));
    }
}
