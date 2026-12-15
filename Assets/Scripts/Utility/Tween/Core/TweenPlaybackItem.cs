using Innoveam;
using System;
using UnityEngine;

[Serializable]
public class TweenPlaybackItem
{
    [Serializable]
    public enum TweenDelayMode
    {
        None,
        WaitForSeconds,
        WaitForPrevious,
    }

    public TweenDelayMode delayMode;

    /// <summary>
    /// WaitForSeconds: seconds after the player starts.
    /// WaitForPrevious: extra seconds after the previous item completes (0 = start right away).
    /// </summary>
    [Tooltip("WaitForSeconds: seconds after the player starts.\nWaitForPrevious: extra seconds after the previous item completes.")]
    [DrawIf("delayMode", TweenDelayMode.None, DrawIfAttribute.ComparisonType.Equals)] public float delay;

    // Time waited since the previous item completed (WaitForPrevious only). Runtime state, reset by TweenPlayer.Stop().
    [NonSerialized] public float delayElapsed;

    [SerializeReference, TweenModulePicker] public TweenModuleBase module;

    [Disabled] public bool isPlaying;
    [Disabled] public bool hasCompleted;
}