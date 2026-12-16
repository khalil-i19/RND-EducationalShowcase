using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Base of the effects shown around the object opened in the View: follows <see cref="ShowcaseViewer"/> and measures the
/// object's world bounding box. One effect in the scene serves every <see cref="ShowcaseViewable"/>, except the ones
/// marked as an environment.
/// </summary>
public abstract class ShowcaseEffect : MonoBehaviour
{
    [SerializeField] ShowcaseViewer viewer;

    HologramReveal reveal;
    Bounds targetBounds;
    bool measured;
    readonly List<Renderer> renderers = new List<Renderer>();

    /// <summary>The open object; null when there is none, it is closing, or it is an environment.</summary>
    protected Transform Target { get; private set; }
    /// <summary>There is an object and its reveal (hologram) has started playing, i.e. it no longer waits for the camera.</summary>
    protected bool IsTargetAppearing => Target != null && (reveal == null || reveal.Progress > 0f);
    /// <summary>There is an object and it is completely revealed.</summary>
    protected bool IsTargetShown => Target != null && (reveal == null || reveal.Progress >= 1f);

    /// <summary>Another object was opened (or an environment: <see cref="Target"/> is null). Drop what still shows.</summary>
    protected virtual void OnTargetChanged() { }
    /// <summary>The object is completely hidden.</summary>
    protected virtual void OnTargetHidden() { }

    /// <summary>
    /// The object's world bounding box, measured once per opening: parts that move afterwards (disassembly, spinning
    /// rotor) don't resize the effects. Cheap once measured; false while the object has nothing to measure yet.
    /// </summary>
    protected bool TryGetBounds(out Bounds bounds)
    {
        bounds = default;
        if (Target == null) return false;
        if (measured) { bounds = targetBounds; return true; }

        // Looked up at every opening: models may be loaded at runtime.
        Target.GetComponentsInChildren(false, renderers);
        bool found = false;
        for (int i = 0; i < renderers.Count; i++)
        {
            if (!renderers[i].enabled) continue;
            if (found) bounds.Encapsulate(renderers[i].bounds);
            else { bounds = renderers[i].bounds; found = true; }
        }
        renderers.Clear();
        targetBounds = bounds;
        measured = found;
        return found;
    }

    void OnOpened(ShowcaseViewable viewable)
    {
        Target = viewable.IsEnvironment ? null : viewable.FocusTarget;
        reveal = viewable.Reveal;
        measured = false;
        OnTargetChanged();
    }

    // What already shows fades by itself while the object hides.
    void OnClosing() => Target = null;

    void OnClosed()
    {
        Target = null;
        OnTargetHidden();
    }

    protected virtual void OnEnable()
    {
        if (viewer == null) return;
        viewer.OnOpened.AddListener(OnOpened);
        viewer.OnClosing.AddListener(OnClosing);
        viewer.OnClosed.AddListener(OnClosed);
        if (viewer.IsOpen) OnOpened(viewer.Current);
    }

    protected virtual void OnDisable()
    {
        Target = null;
        if (viewer == null) return;
        viewer.OnOpened.RemoveListener(OnOpened);
        viewer.OnClosing.RemoveListener(OnClosing);
        viewer.OnClosed.RemoveListener(OnClosed);
    }
}
