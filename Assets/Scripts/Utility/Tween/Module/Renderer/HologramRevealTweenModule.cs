using UnityEngine;

/// <summary>Drives a <see cref="HologramReveal"/> from a TweenPlayer. Hide is Show played in reverse.</summary>
[System.Serializable]
[DisabledTweenModule] // Temporarily hidden from the module picker; HologramReveal is driven directly for now.
public class HologramRevealTweenModule : TweenModuleBase
{
    public enum Transition
    {
        Show,
        Hide,
    }

    public HologramReveal target;
    public Transition transition = Transition.Show;

    public override void SetLogic()
    {
        logic = new HologramRevealTweenLogic();
    }
}
