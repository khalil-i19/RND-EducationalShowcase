using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Keeps the models under this object whole while <see cref="CutoutVolume"/>s cut everything around them (the rotor
/// inside an opened casing). Works on models shown by <see cref="UnlitModel"/>.
///
/// Set per renderer with a property block, so it is independent of which materials the model shares or swaps at runtime.
/// Those renderers leave the SRP Batcher (one extra setup each), and only while this is enabled. After adding deeper
/// renderers at runtime, call <see cref="Refresh"/>.
/// </summary>
[AddComponentMenu("Showcase/Cutout Exempt")]
public class CutoutExempt : MonoBehaviour
{
    static readonly int ExemptId = Shader.PropertyToID("_CutoutExempt");
    static readonly HashSet<Transform> exempt = new HashSet<Transform>();
    static MaterialPropertyBlock block;

    readonly List<MeshRenderer> renderers = new List<MeshRenderer>();

    /// <summary>Is the object (a renderer's or its collider's) left whole?</summary>
    public static bool Contains(Transform target) => exempt.Contains(target);

    public void Refresh()
    {
        if (!isActiveAndEnabled) return;
        Set(false);
        GetComponentsInChildren(true, renderers);
        Set(true);
    }

    void Set(bool on)
    {
        block ??= new MaterialPropertyBlock();
        for (int i = 0; i < renderers.Count; i++)
        {
            MeshRenderer r = renderers[i];
            if (r == null) continue;

            if (on) exempt.Add(r.transform);
            else exempt.Remove(r.transform);

            if (on)
            {
                r.GetPropertyBlock(block);
                block.SetFloat(ExemptId, 1f);
                r.SetPropertyBlock(block);
            }
            else
            {
                r.SetPropertyBlock(null);
            }
        }
    }

    void OnEnable() => Refresh();

    void OnDisable()
    {
        Set(false);
        renderers.Clear();
    }

    // Static state survives "Enter Play Mode without domain reload": start clean each session.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState() => exempt.Clear();
}
