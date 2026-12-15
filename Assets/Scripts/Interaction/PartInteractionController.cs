using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UIElements;

/// <summary>
/// Hover and selection of <see cref="InteractablePart"/>s, and their highlight styles.
///
/// - Hover: the part under the pointer (mouse/pen; on touch only while a finger is down) gets the hover style.
/// - Click/tap: selects the part under the pointer (selected style), or deselects on empty space.
///   A press that moves more than <see cref="clickDragThreshold"/> is a camera drag, not a click, so this sits
///   happily next to SceneViewController's left-drag orbit.
/// - Nested parts: the outermost part is picked first; each click on the selection goes one level deeper, towards the
///   part under the pointer. Next to the selection, its sibling parts are picked.
/// - Detached parts (<see cref="InteractablePart.Detached"/>, e.g. disassembled ones) are picked directly.
/// - What a CutoutVolume cuts away can't be picked: the pointer reaches what is visible behind it.
/// - Selecting a part moves the camera to it (<see cref="focusOnSelect"/>), through the SceneViewController rig that the
///   Cinemachine view camera follows. Only the part's bounds are used: no anchors on the model.
/// - While anything is being animated (<see cref="SetSuspended"/>, e.g. by a DisassemblySequence) nothing can be hovered
///   or selected, and the current selection is dropped.
/// - Presses over the <see cref="pointerBlockers"/> (screen-space UI) are left to the UI.
///
/// Highlight: this component only publishes what is hovered/selected and the styles (<see cref="PartHighlights"/>);
/// <see cref="PartHighlightFeature"/> (on the URP renderers) draws the inward outline and fill tint.
///
/// Input is read through the Input System (the legacy Input Manager is disabled in this project). No per-frame allocations.
/// </summary>
[DisallowMultipleComponent]
public class PartInteractionController : MonoBehaviour
{
    [Serializable]
    public struct HighlightStyle
    {
        [ColorUsage(true, true)] public Color outlineColor;
        [Tooltip("Stroke width in screen pixels, drawn inward from the part's silhouette.")]
        [Range(0f, 16f)] public float outlineWidth;
        [Tooltip("Tint added over the part; alpha = strength (0 = outline only).")]
        [ColorUsage(true, true)] public Color fillColor;
    }

    [Header("Picking")]
    [Tooltip("Camera used for picking. Empty = Camera.main (looked up once).")]
    [SerializeField] Camera targetCamera;
    [SerializeField] LayerMask raycastMask = ~0;
    [SerializeField, Min(0.01f)] float maxDistance = 1000f;
    [Tooltip("Screen-space documents (toolbar, info panel...): the pointer over one of their elements doesn't hover or pick.")]
    [SerializeField] UIDocument[] pointerBlockers;
    [Tooltip("Pixels a press may move and still count as a click (more = camera drag).")]
    [SerializeField, Min(0f)] float clickDragThreshold = 8f;
    [SerializeField] bool deselectOnEmptyClick = true;
    [Tooltip("Clicking the selected part again deselects it.")]
    [SerializeField] bool toggleOnReselect = false;

    [Header("Camera focus")]
    [Tooltip("Move the camera to a part when it is selected.")]
    [SerializeField] bool focusOnSelect = true;
    [Tooltip("Rig followed by the Cinemachine view camera. Empty = the one in the scene (looked up once).")]
    [SerializeField] SceneViewController view;

    [Header("Highlight (drawn by PartHighlightFeature)")]
    [SerializeField] HighlightStyle hoverStyle = new HighlightStyle
    {
        outlineColor = new Color(0.55f, 0.88f, 1f, 0.8f),
        outlineWidth = 3f,
        fillColor = new Color(0.15f, 0.6f, 1f, 0.08f),
    };
    [SerializeField] HighlightStyle selectedStyle = new HighlightStyle
    {
        outlineColor = new Color(1f, 0.78f, 0.3f, 1f),
        outlineWidth = 5f,
        fillColor = new Color(1f, 0.7f, 0.2f, 0.1f),
    };

    [Header("Events")]
    public UnityEvent<InteractablePart> OnPartSelected;
    public UnityEvent OnPartDeselected;

    /// <summary>Hovered part changed (null = nothing hovered).</summary>
    public event Action<InteractablePart> HoveredChanged;
    /// <summary>Selected part changed (null = deselected).</summary>
    public event Action<InteractablePart> SelectionChanged;

    Collider lastHitCollider;
    InteractablePart lastHitPart;
    // Only used while something is cut open. More colliders than this in line with the pointer are ignored.
    readonly RaycastHit[] hits = new RaycastHit[32];

    // Applied in LateUpdate, after SceneViewController has handled the click that caused it (a press stops camera moves).
    InteractablePart pendingFocus;

    bool pressing;
    bool pressIsDrag;
    Vector2 pressPosition;

    // Whoever is animating parts right now. Static, so they need no reference to the controller of the view.
    static readonly HashSet<object> suspenders = new HashSet<object>();

    /// <summary>Parts are being animated: no hover, no selection.</summary>
    public static bool IsSuspended => suspenders.Count > 0;

    public InteractablePart Hovered { get; private set; }
    public InteractablePart Selected { get; private set; }

    #region PUBLIC
    /// <summary>
    /// Turns hover and selection off while <paramref name="owner"/> animates parts. They come back once every owner has
    /// resumed, so always resume when the owner is disabled too.
    /// </summary>
    public static void SetSuspended(object owner, bool suspended)
    {
        if (suspended) suspenders.Add(owner);
        else suspenders.Remove(owner);
    }

    // Static state survives "Enter Play Mode without domain reload": start clean each session.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState() => suspenders.Clear();

    public void Select(InteractablePart part)
    {
        // ReferenceEquals: a destroyed part compares == null, and must still be replaced by a real null.
        if (ReferenceEquals(part, Selected)) return;
        if (part != null && IsSuspended) return;

        InteractablePart previous = Selected;
        Selected = part;
        if (previous != null) previous.SetSelected(false);
        if (part != null) part.SetSelected(true);

        if (part != null) OnPartSelected?.Invoke(part);
        else OnPartDeselected?.Invoke();
        SelectionChanged?.Invoke(part);

        pendingFocus = focusOnSelect ? part : null;
    }

    public void Deselect() => Select(null);

    /// <summary>Moves the camera to <paramref name="part"/> (with its sub-parts) without selecting it.</summary>
    public void Focus(InteractablePart part)
    {
        if (part == null || !part.TryGetBounds(out Bounds bounds)) return;
        if (view == null) view = FindAnyObjectByType<SceneViewController>(FindObjectsInactive.Include);
        if (view == null) return;

        Camera cam = GetCamera();
        view.FocusOn(bounds, cam != null ? cam.nearClipPlane : 0.1f);
    }

    public HighlightStyle HoverStyle { get => hoverStyle; set => hoverStyle = value; }
    public HighlightStyle SelectedStyle { get => selectedStyle; set => selectedStyle = value; }
    #endregion

    #region INPUT
    void HandlePointer()
    {
        Pointer pointer = Pointer.current;
        Camera cam = GetCamera();
        if (pointer == null || cam == null)
        {
            SetHovered(null);
            return;
        }

        Vector2 position = pointer.position.ReadValue();
        ButtonControl press = pointer.press;
        bool isTouch = pointer is Touchscreen;

        if (press.wasPressedThisFrame)
        {
            // Presses on the UI belong to the UI: no click, and no hover change while held.
            pressing = !UIPointerUtility.IsOverAny(pointerBlockers, position);
            pressIsDrag = false;
            pressPosition = position;
        }

        // A second finger makes it a camera gesture (pinch/pan), even if the primary finger barely moved.
        if (pressing && !pressIsDrag && ((position - pressPosition).sqrMagnitude > clickDragThreshold * clickDragThreshold
            || (isTouch && SceneViewController.CountTouches((Touchscreen)pointer) > 1)))
        {
            pressIsDrag = true;
        }

        // Freeze hover while dragging the camera: the part under the pointer changes every frame and would flicker.
        bool dragging = pressing && pressIsDrag;
        if (!dragging)
        {
            bool canHover = (!isTouch || press.isPressed) && !UIPointerUtility.IsOverAny(pointerBlockers, position);
            SetHovered(canHover ? Raycast(cam, position) : null);
        }

        if (press.wasReleasedThisFrame)
        {
            if (pressing && !pressIsDrag)
            {
                InteractablePart part = Raycast(cam, position);
                if (part != null && part == Selected && !toggleOnReselect)
                {
                    // Already selected: bring the camera back to it.
                    if (focusOnSelect) pendingFocus = part;
                }
                else if (part != null) Select(part == Selected ? null : part);
                else if (deselectOnEmptyClick) Deselect();
            }
            pressing = false;
            pressIsDrag = false;

            // A lifted finger hovers nothing.
            if (isTouch) SetHovered(null);
        }
    }

    InteractablePart Raycast(Camera cam, Vector2 screenPosition)
    {
        Ray ray = cam.ScreenPointToRay(screenPosition);
        Collider hitCollider;
        if (CutoutVolume.IsCutting) hitCollider = RaycastThroughCuts(ray);
        else hitCollider = Physics.Raycast(ray, out RaycastHit hit, maxDistance, raycastMask, QueryTriggerInteraction.Ignore) ? hit.collider : null;
        if (hitCollider == null) return null;

        // Look the part up only when the hit collider changes.
        if (hitCollider != lastHitCollider)
        {
            lastHitCollider = hitCollider;
            lastHitPart = hitCollider.GetComponentInParent<InteractablePart>();
        }
        return ResolveLevel(lastHitPart);
    }

    /// <summary>Nearest collider counting only what is left of each one after the CutoutVolumes.</summary>
    Collider RaycastThroughCuts(Ray ray)
    {
        int count = Physics.RaycastNonAlloc(ray, hits, maxDistance, raycastMask, QueryTriggerInteraction.Ignore);
        Collider nearest = null;
        float nearestDistance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            Collider candidate = hits[i].collider;
            float distance = hits[i].distance;
            if (!CutoutExempt.Contains(candidate.transform))
            {
                float visible = CutoutVolume.SkipCut(ray, distance);
                if (visible > distance)
                {
                    // Is there anything of it left behind the cut? Find its far side by looking back.
                    float beyond = distance + candidate.bounds.size.magnitude + 0.01f;
                    var back = new Ray(ray.GetPoint(beyond), -ray.direction);
                    if (!candidate.Raycast(back, out RaycastHit far, beyond) || beyond - far.distance <= visible) continue;
                    distance = visible;
                }
            }
            if (distance >= nearestDistance) continue;
            nearest = candidate;
            nearestDistance = distance;
        }
        return nearest;
    }

    /// <summary>
    /// Which level of a nested part the pointer means: the outermost part around <paramref name="hit"/> that is still
    /// inside whatever already contains the selection. Hitting a part's own mesh while inside it picks that part.
    /// </summary>
    InteractablePart ResolveLevel(InteractablePart hit)
    {
        InteractablePart pick = null;
        for (InteractablePart part = hit; part != null; part = part.Parent)
        {
            if (!part.isActiveAndEnabled) continue;
            if (Selected != null && Selected.IsInside(part)) return pick != null ? pick : part;
            pick = part;
            if (part.Detached) break;
        }
        return pick;
    }

    void SetHovered(InteractablePart part)
    {
        if (ReferenceEquals(part, Hovered)) return;

        InteractablePart previous = Hovered;
        Hovered = part;
        if (previous != null) previous.SetHovered(false);
        if (part != null) part.SetHovered(true);
        HoveredChanged?.Invoke(part);
    }

    Camera GetCamera()
    {
        if (targetCamera == null) targetCamera = Camera.main;
        return targetCamera;
    }
    #endregion

    #region UNITY
    void OnDisable()
    {
        PartHighlights.Clear();
        // Leaving the view (this object turned off) closes the info panel too.
        Deselect();
        SetHovered(null);
        pressing = false;
        pressIsDrag = false;
    }

    void Update()
    {
        if (IsSuspended)
        {
            SetHovered(null);
            Deselect();
            // A press that started before or meanwhile is not a click afterwards.
            pressing = false;
            pressIsDrag = false;
            return;
        }

        // Parts disabled or destroyed while hovered/selected are dropped (with their exit events).
        if (!ReferenceEquals(Hovered, null) && (Hovered == null || !Hovered.isActiveAndEnabled)) SetHovered(null);
        if (!ReferenceEquals(Selected, null) && (Selected == null || !Selected.isActiveAndEnabled)) Deselect();

        HandlePointer();
    }

    // Published every frame (cheap field writes), so style tweaks in the inspector show up live.
    void LateUpdate()
    {
        if (!ReferenceEquals(pendingFocus, null))
        {
            Focus(pendingFocus);
            pendingFocus = null;
        }

        PartHighlights.Selected = Selected;
        PartHighlights.Hovered = Hovered;
        PartHighlights.SelectedStyle = selectedStyle;
        PartHighlights.HoveredStyle = hoverStyle;
    }
    #endregion
}
