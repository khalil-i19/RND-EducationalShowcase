using UnityEngine;

[System.Serializable]
[DisabledTweenModule]
public class RotateTweenModule : TweenModuleBase
{
    public GameObject target;

    public float degree;
    public Vector3 upAxis;

    public Vector3 from;
    public Vector3 to;

    override public void SetLogic()
    {
        logic = new RotateTweenLogic();
    }
}
