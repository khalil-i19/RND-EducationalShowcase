using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// A part of a model the user can hover and select (picked by <see cref="PartInteractionController"/>), with the
/// information shown in the part info panel (<see cref="PartInfoPanel"/>).
///
/// Recursive: a part can hold sub-parts, which can hold their own, to any depth. Parts nested below this one in the
/// hierarchy are sub-parts automatically; parts elsewhere are listed in <see cref="subParts"/> or added with
/// <see cref="AddSubPart"/>. A part is outlined and framed together with all its sub-parts. Clicking goes one level
/// deeper each time (see <see cref="PartInteractionController"/>).
///
/// Needs a collider on this object, a child or a sub-part (Reset adds a BoxCollider fitted to the mesh when there is none).
///
/// Nothing is assumed about the model (it may be loaded at runtime from a remote source): the camera focuses on the
/// renderers' world bounds (<see cref="TryGetBounds"/>), so pivots, scale and anchors don't matter. Parts may be added
/// in any order; after adding plain renderers to an existing part, call <see cref="RefreshRenderers"/>.
///
/// Highlighting is drawn by the controller (stencil mask + outline, see Showcase/PartHighlightMask/Outline); this
/// component only lists which renderers belong to the part.
/// </summary>
[DisallowMultipleComponent]
public class InteractablePart : MonoBehaviour
{
    [Header("Info")]
    [Tooltip("Display name. Empty = the GameObject's name.")]
    [SerializeField] string partName;
    [SerializeField] string category;
    [SerializeField, TextArea(3, 12)] string description;

    [Header("Sub-parts")]
    [Tooltip("Parts inside this one that are NOT below it in the hierarchy. Nested InteractableParts are found automatically and don't need listing.")]
    [SerializeField] List<InteractablePart> subParts = new List<InteractablePart>();

    [Header("Highlight")]
    [Tooltip("This part's own renderers, outlined while hovered/selected. Empty = every mesh under this object that doesn't belong to a nested InteractablePart. Sub-parts are always added.")]
    [SerializeField] MeshRenderer[] renderers;

    [Header("Events")]
    public UnityEvent OnHoverEnter;
    public UnityEvent OnHoverExit;
    public UnityEvent OnSelected;
    public UnityEvent OnDeselected;

    // Set when this part was put under another one by reference instead of by hierarchy.
    InteractablePart linkedParent;

    // Resolved on first use, null = stale (see Invalidate). Renderer + its mesh, so drawing does no lookups per frame.
    List<InteractablePart> children;
    Renderer[] boundsRenderers;
    MeshRenderer[] highlightRenderers;
    Mesh[] highlightMeshes;

    public string PartName => string.IsNullOrEmpty(partName) ? name : partName;
    public string Category => category;
    public string Description => description;

    /// <summary>The part this one is a sub-part of; null at the top level.</summary>
    public InteractablePart Parent
    {
        get
        {
            if (linkedParent != null) return linkedParent;
            Transform above = transform.parent;
            return above != null ? above.GetComponentInParent<InteractablePart>(true) : null;
        }
    }

    /// <summary>Direct sub-parts (each has its own). Entries can be null if destroyed.</summary>
    public IReadOnlyList<InteractablePart> SubParts => GetChildren();

    /// <summary>
    /// Taken off its parent part (disassembled): it is picked directly, instead of through the parts around it. It stays
    /// a sub-part in every other way.
    /// </summary>
    public bool Detached { get; set; }

    public bool IsHovered { get; private set; }
    public bool IsSelected { get; private set; }

    #region PUBLIC
    /// <summary>Changes the info at runtime (e.g. from localized data). Re-show the panel to see it.</summary>
    public void SetInfo(string newName, string newCategory, string newDescription)
    {
        partName = newName;
        category = newCategory;
        description = newDescription;
    }

    /// <summary>
    /// Adds a sub-part that isn't below this one in the hierarchy (nested parts need no call). It leaves its
    /// previous parent part. Refused if it would make a loop.
    /// </summary>
    public void AddSubPart(InteractablePart part)
    {
        if (Link(part) && !subParts.Contains(part)) subParts.Add(part);
    }

    /// <summary>Is this <paramref name="ancestor"/>, or one of its sub-parts at any depth?</summary>
    public bool IsInside(InteractablePart ancestor)
    {
        for (InteractablePart part = this; part != null; part = part.Parent)
        {
            if (part == ancestor) return true;
        }
        return false;
    }

    /// <summary>World bounds of this part with all its sub-parts, as they are now. False if there is nothing to measure.</summary>
    public bool TryGetBounds(out Bounds bounds)
    {
        if (boundsRenderers == null) CollectRenderers();

        bounds = default;
        bool any = false;
        for (int i = 0; i < boundsRenderers.Length; i++)
        {
            Renderer r = boundsRenderers[i];
            if (r == null || !r.gameObject.activeInHierarchy) continue;
            if (!SceneViewController.TryGetWorldBounds(r, out Bounds b)) continue;

            // Broken remote meshes can report NaN/infinite bounds, which would send the camera away.
            float check = b.center.sqrMagnitude + b.extents.sqrMagnitude;
            if (float.IsNaN(check) || float.IsInfinity(check)) continue;

            if (any) bounds.Encapsulate(b);
            else { bounds = b; any = true; }
        }
        return any;
    }

    /// <summary>Renderers to highlight (sub-parts included) and their meshes (same length). Entries can be null if destroyed.</summary>
    public int GetHighlightTargets(out MeshRenderer[] targetRenderers, out Mesh[] targetMeshes)
    {
        if (highlightRenderers == null) CollectRenderers();
        targetRenderers = highlightRenderers;
        targetMeshes = highlightMeshes;
        return highlightRenderers.Length;
    }

    /// <summary>Call after adding/removing child renderers at runtime.</summary>
    public void RefreshRenderers() => Invalidate();
    #endregion

    #region CONTROLLER
    // Set by PartInteractionController only; it owns the hover/selection state.
    internal void SetHovered(bool hovered)
    {
        if (IsHovered == hovered) return;
        IsHovered = hovered;
        (hovered ? OnHoverEnter : OnHoverExit)?.Invoke();
    }

    internal void SetSelected(bool selected)
    {
        if (IsSelected == selected) return;
        IsSelected = selected;
        (selected ? OnSelected : OnDeselected)?.Invoke();
    }
    #endregion

    #region COLLIDER
    /// <summary>
    /// Fits <paramref name="box"/> to <paramref name="mesh"/>'s local bounds. Pickers use boxes rather than
    /// MeshColliders: no cooking hitch, tiny memory, and raycasts stay cheap on high-poly parts (notably on WebGL).
    /// </summary>
    public static void FitBoxCollider(BoxCollider box, Mesh mesh)
    {
        if (box == null || mesh == null) return;
        Bounds bounds = mesh.bounds;
        box.center = bounds.center;
        box.size = bounds.size;
    }
    #endregion

    #region PRIVATE
    /// <summary>Makes <paramref name="part"/> a sub-part of this one. False if that would make a loop.</summary>
    bool Link(InteractablePart part)
    {
        if (part == null) return false;
        if (IsInside(part))
        {
            Debug.LogWarning($"[{nameof(InteractablePart)}] \"{part.PartName}\" can't be a sub-part of \"{PartName}\": it already contains it.", this);
            return false;
        }

        InteractablePart oldParent = part.Parent;
        if (oldParent != null) oldParent.Invalidate();
        part.linkedParent = this;
        Invalidate();
        return true;
    }

    /// <summary>Forgets the cached sub-parts and renderers of this part and everything above it.</summary>
    void Invalidate()
    {
        for (InteractablePart part = this; part != null; part = part.Parent)
        {
            part.children = null;
            part.boundsRenderers = null;
            part.highlightRenderers = null;
            part.highlightMeshes = null;
        }
    }

    List<InteractablePart> GetChildren()
    {
        if (children != null) return children;

        children = new List<InteractablePart>();
        if (subParts != null)
        {
            for (int i = 0; i < subParts.Count; i++)
            {
                InteractablePart part = subParts[i];
                if (part != null && part.Parent == this && !children.Contains(part)) children.Add(part);
            }
        }
        foreach (InteractablePart part in GetComponentsInChildren<InteractablePart>(true))
        {
            if (part != this && part.Parent == this && !children.Contains(part)) children.Add(part);
        }
        return children;
    }

    /// <summary>Adds this part's own renderers, then those of its sub-parts, all the way down.</summary>
    void Gather(List<Renderer> list, HashSet<Renderer> seen)
    {
        if (renderers != null && renderers.Length > 0)
        {
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null && seen.Add(renderers[i])) list.Add(renderers[i]);
            }
        }
        else
        {
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                // Particles, trails and lines have no stable bounds to frame.
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (r.GetComponentInParent<InteractablePart>(true) == this && seen.Add(r)) list.Add(r);
            }
        }

        List<InteractablePart> parts = GetChildren();
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i] != null) parts[i].Gather(list, seen);
        }
    }

    void CollectRenderers()
    {
        var list = new List<Renderer>();
        Gather(list, new HashSet<Renderer>());
        boundsRenderers = list.ToArray();

        var outlined = new List<MeshRenderer>(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] is MeshRenderer meshRenderer) outlined.Add(meshRenderer);
        }

        highlightRenderers = outlined.ToArray();
        highlightMeshes = new Mesh[outlined.Count];
        for (int i = 0; i < outlined.Count; i++)
        {
            highlightMeshes[i] = outlined[i].TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;

            // Static batching merges meshes: sharedMesh would be the whole combined batch, so the outline would be wrong.
            if (outlined[i].isPartOfStaticBatch)
            {
                highlightMeshes[i] = null;
                Debug.LogWarning($"[{nameof(InteractablePart)}] \"{outlined[i].name}\" is static-batched and can't be outlined. Untick Batching Static on the parts.", outlined[i]);
            }
        }
    }

    bool HasOwnCollider()
    {
        Collider[] colliders = GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            if (colliders[i].GetComponentInParent<InteractablePart>(true) == this) return true;
        }
        return false;
    }
    #endregion

    #region UNITY
    void Reset()
    {
        partName = name;

        // A box fitted to the mesh: cheap to raycast and nothing to cook (see FitBoxCollider).
        if (!HasOwnCollider() && TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null)
        {
            FitBoxCollider(gameObject.AddComponent<BoxCollider>(), filter.sharedMesh);
        }
    }

    void Awake()
    {
        for (int i = 0; i < subParts.Count; i++) Link(subParts[i]);
        // Added at runtime: the parts above may have cached their content without this one.
        Invalidate();

        if (subParts.Count == 0 && GetComponentInChildren<Collider>(true) == null)
        {
            Debug.LogWarning($"[{nameof(InteractablePart)}] \"{PartName}\" has no collider, so it can't be hovered or selected. Add one in the editor (e.g. a BoxCollider).", this);
        }
    }
    #endregion
}
