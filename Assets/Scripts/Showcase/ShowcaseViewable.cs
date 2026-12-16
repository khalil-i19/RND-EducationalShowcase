using System;
using UnityEngine;

/// <summary>
/// Something the showcase can open in the View (a machine, a facility...). Holds only what is specific to it; the
/// switching between menu and view (menu, ViewControl, view camera, toolbar, interaction) is done once, by
/// <see cref="ShowcaseViewer"/>.
///
/// Menu item: call <see cref="Open"/>. Back (SceneViewController.OnExitRequested) calls ShowcaseViewer.Close, which
/// hides whatever is open.
/// </summary>
[DisallowMultipleComponent]
public class ShowcaseViewable : MonoBehaviour
{
    [Tooltip("Shown on open, hidden on close. Empty = the HologramReveal on this object.")]
    [SerializeField] HologramReveal reveal;
    [Tooltip("Turned on when opened and off once hidden (e.g. Machine, Complex). Empty = nothing to turn on/off.")]
    [SerializeField] GameObject root;
    [Tooltip("What the camera frames and is kept looking at. Empty = this transform.")]
    [SerializeField] Transform focusTarget;
    [Tooltip("A place seen from inside (building, facility) rather than an object: no effects (corners, rings) around it.")]
    [SerializeField] bool isEnvironment;

    [Header("Overview (shown in the side panel on open)")]
    [SerializeField] string title;
    [SerializeField] string category;
    [Tooltip("Empty = no overview panel.")]
    [SerializeField, TextArea(4, 16)] string description;

    [Header("Camera start")]
    [Tooltip("Optional: the view starts with the camera here, looking along this transform's forward (blue) axis, e.g. inside a building. Frame (F) comes back here. Empty = frame the focus target from outside.")]
    [SerializeField] Transform viewpoint;
    [Tooltip("Preferred distance from the camera to the point it orbits around, when starting at the viewpoint.")]
    [SerializeField, Min(0.1f)] float viewpointPivotDistance = 4f;

    public HologramReveal Reveal => reveal;
    public GameObject Root => root;
    public Transform FocusTarget => focusTarget != null ? focusTarget : transform;
    public bool IsEnvironment => isEnvironment;
    public Transform Viewpoint => viewpoint;
    public float ViewpointPivotDistance => viewpointPivotDistance;

    public string Title => string.IsNullOrEmpty(title) ? name : title;
    public string Category => category;
    public string Description => description;
    public bool HasOverview => !string.IsNullOrEmpty(description);

    /// <summary>Opened in the View; its root is active and the reveal has started.</summary>
    public event Action Opened;
    /// <summary>The user left the View: raised right before the reveal starts hiding this.</summary>
    public event Action Closing;
    /// <summary>Completely hidden, right before its root is turned off. Always raised, also when Closing was skipped.</summary>
    public event Action Closed;

    // Raised by ShowcaseViewer only.
    internal void NotifyOpened() => Opened?.Invoke();
    internal void NotifyClosing() => Closing?.Invoke();
    internal void NotifyClosed() => Closed?.Invoke();

    /// <summary>Opens this in the View (for menu items).</summary>
    public void Open()
    {
        if (ShowcaseViewer.Instance == null)
        {
            Debug.LogWarning($"[{nameof(ShowcaseViewable)}] No {nameof(ShowcaseViewer)} in the scene: can't open \"{name}\".", this);
            return;
        }
        ShowcaseViewer.Instance.Open(this);
    }

    void Reset()
    {
        reveal = GetComponent<HologramReveal>();
    }

    void Awake()
    {
        if (reveal == null) reveal = GetComponent<HologramReveal>();
    }
}
