using UnityEngine;

/// <summary>
/// Shows every model under this object unlit (see <see cref="UnlitModelLighting"/>), without touching the model's
/// own materials. Put it on a model root, or on the parent that remote models are instantiated under: children added
/// later are converted automatically (direct children; call <see cref="Refresh"/> after adding deeper ones).
///
/// Play mode only: in Edit mode the scene keeps its lit materials, so nothing runtime-made can be saved into it.
/// Disabling the component restores the original materials; deactivating the GameObject does not.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-100)]   // before HologramReveal.Awake, so it captures the unlit materials directly
public class UnlitModel : MonoBehaviour
{
    [Tooltip("Showcase/UnlitModel. Referenced here so it is included in builds.")]
    [SerializeField] Shader unlitShader;
    [Tooltip("Global (shared by every UnlitModel): camera-headlight shading. 0 = flat unlit colour; higher darkens faces turned away from the camera so shapes stay readable. It follows the camera, so it looks the same from every angle.")]
    [SerializeField, Range(0f, 1f)] float shading = UnlitModelLighting.DefaultShading;

    bool applied;

    /// <summary>Converts the hierarchy again (e.g. after a remote model was loaded somewhere below a direct child).</summary>
    public void Refresh()
    {
        if (!Application.isPlaying || !isActiveAndEnabled) return;
        UnlitModelLighting.Apply(gameObject);
        applied = true;
    }

    void Awake()
    {
        UnlitModelLighting.UnlitShader = unlitShader;
    }

    void OnEnable()
    {
        if (!Application.isPlaying) return;
        UnlitModelLighting.UnlitShader = unlitShader;
        UnlitModelLighting.Shading = shading;
        Refresh();
    }

    void OnDisable()
    {
        // Only an explicit disable of this component reverts. GameObject deactivation (or destruction) keeps the
        // unlit materials, so re-activating doesn't convert everything again.
        if (!Application.isPlaying || !applied || !gameObject.activeInHierarchy) return;
        UnlitModelLighting.Revert(gameObject);
        applied = false;
    }

    void OnTransformChildrenChanged() => Refresh();

#if UNITY_EDITOR
    void Reset() => OnValidate();

    void OnValidate()
    {
        if (unlitShader == null) unlitShader = Shader.Find(UnlitModelLighting.ShaderName);
        if (Application.isPlaying && isActiveAndEnabled) UnlitModelLighting.Shading = shading;
    }
#endif
}
