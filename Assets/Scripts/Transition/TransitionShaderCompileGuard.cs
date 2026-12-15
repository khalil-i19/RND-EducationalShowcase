/// <summary>
/// Editor-only fix for a one-frame "full hologram" flash at the start of a transition.
/// The Editor compiles shader variants asynchronously and draws a flat cyan placeholder until they are
/// ready. RevealLit / Hologram / SphereTransitionHologram variants are only requested when a transition
/// starts, so their first frames would show that placeholder over the whole object.
/// While any transition holds this guard, async compilation is switched off: the Editor stalls once
/// instead. Builds (WebGL included) ship precompiled shaders and never show the placeholder, so this
/// compiles to nothing there.
/// </summary>
public static class TransitionShaderCompileGuard
{
#if UNITY_EDITOR
    static int holders;
    static bool savedAllowAsync = true;
#endif

    /// <summary>Pass true when a transition starts drawing its materials, false when it stops. Calls must be paired.</summary>
    public static void Hold(bool hold)
    {
#if UNITY_EDITOR
        if (hold)
        {
            if (holders++ == 0)
            {
                savedAllowAsync = UnityEditor.ShaderUtil.allowAsyncCompilation;
                UnityEditor.ShaderUtil.allowAsyncCompilation = false;
            }
        }
        else if (holders > 0 && --holders == 0)
        {
            UnityEditor.ShaderUtil.allowAsyncCompilation = savedAllowAsync;
        }
#endif
    }

#if UNITY_EDITOR
    // Static state survives "Enter Play Mode without domain reload": start clean each session.
    [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState()
    {
        if (holders > 0) UnityEditor.ShaderUtil.allowAsyncCompilation = savedAllowAsync;
        holders = 0;
    }
#endif
}
