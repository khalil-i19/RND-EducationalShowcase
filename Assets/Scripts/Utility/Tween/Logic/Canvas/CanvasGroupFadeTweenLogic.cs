using UnityEngine;

public class CanvasGroupFadeTweenLogic : TweenLogicBase
{
    public override void OnTweenUpdate(float durationPassed, float duration, TweenPlaybackMode playbackMode, TweenEaseType easeType, TweenModuleBase module)
    {
        if (module is CanvasGroupFadeTweenModule fadeModule && fadeModule.target != null)
        {
            if (fadeModule.target.TryGetComponent<CanvasGroup>(out CanvasGroup canvasGroup))
            {
                float alpha = Mathf.Clamp01(durationPassed / duration);
                alpha = Mathf.Lerp(fadeModule.from, fadeModule.to, alpha);
                switch (easeType)
                {
                    case TweenEaseType.Linear:
                        canvasGroup.alpha = alpha;
                        break;
                    case TweenEaseType.EaseIn:
                        canvasGroup.alpha = Mathf.Pow(alpha, 2);
                        break;
                    case TweenEaseType.EaseOut:
                        canvasGroup.alpha = 1 - Mathf.Pow(1 - alpha, 2);
                        break;
                    case TweenEaseType.EaseInOut:
                        canvasGroup.alpha = alpha < 0.5f ? 2 * Mathf.Pow(alpha, 2) : 1 - Mathf.Pow(-2 * alpha + 2, 2) / 2;
                        break;
                    case TweenEaseType.Custom:
                        // Implement custom easing logic here if needed
                        break;
                }
            }
        }
    }
}
