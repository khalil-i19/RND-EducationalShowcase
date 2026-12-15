using DG.Tweening;
using UnityEngine;

public class RotateTweenLogic : TweenLogicBase
{
    public override void OnTweenUpdate(float durationPassed, float duration, TweenPlaybackMode playbackMode, TweenEaseType easeType, TweenModuleBase module)
    {
        if (module is RotateTweenModule rotateModule && rotateModule.target != null)
        {
            float t = durationPassed / duration;
            //float easedT = TweenEaseFunctions.GetEasedValue(t, easeType);
            //Vector3 newRotation = Vector3.Lerp(rotateModule.StartRotation, rotateModule.EndRotation, easedT);

            //Fetch RotateModule
            Vector3 localFrom = rotateModule.from;
            Vector3 localTo = rotateModule.to;

            Vector3 newRotation = Vector3.Lerp(localFrom, localTo, t);
            rotateModule.target.transform.localEulerAngles = newRotation;
        }
    }
}
