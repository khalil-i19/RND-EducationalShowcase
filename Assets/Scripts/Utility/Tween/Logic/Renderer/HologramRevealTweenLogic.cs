using UnityEngine;

public class HologramRevealTweenLogic : TweenLogicBase
{
    public override void OnTweenUpdate(float durationPassed, float duration, TweenPlaybackMode playbackMode, TweenEaseType easeType, TweenModuleBase module)
    {
        if (module is not HologramRevealTweenModule revealModule || revealModule.target == null) return;

        float t = duration > 0f ? Mathf.Clamp01(durationPassed / duration) : 1f;

        // Hide is the Show timeline run backwards: progress(t) = ShowCurve(1 - t).
        bool isShow = revealModule.transition == HologramRevealTweenModule.Transition.Show;
        revealModule.target.EnsureActive();

        float showTime = isShow ? t : 1f - t;
        revealModule.target.SetProgress(Ease(showTime, easeType));
    }

    static float Ease(float t, TweenEaseType easeType)
    {
        switch (easeType)
        {
            case TweenEaseType.EaseIn: return t * t;
            case TweenEaseType.EaseOut: return 1f - (1f - t) * (1f - t);
            case TweenEaseType.EaseInOut: return t < 0.5f ? 2f * t * t : 1f - (-2f * t + 2f) * (-2f * t + 2f) * 0.5f;
            default: return t;
        }
    }
}
