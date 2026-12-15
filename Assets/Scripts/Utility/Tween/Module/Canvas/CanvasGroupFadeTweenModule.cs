using System;
using UnityEngine;

[Serializable]
[DisabledTweenModule]
public class CanvasGroupFadeTweenModule : TweenModuleBase
{
    public GameObject target;

    public float from;
    public float to;

    override public void SetLogic()
    {
        logic = new CanvasGroupFadeTweenLogic();
    }
}
