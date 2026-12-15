using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Scene singleton that switches between the menu and the View, once for every <see cref="ShowcaseViewable"/>:
/// - <see cref="Open"/>: points the view at the viewable (focus target, start viewpoint), turns its root on and shows
///   its reveal, hides the menu, and turns on ViewControl, the view camera and the <see cref="viewObjects"/>.
/// - <see cref="Close"/> (hook SceneViewController.OnExitRequested here): turns the view controls off and hides the
///   viewable; once its reveal has finished hiding, the menu comes back, the view camera goes off and the viewable's
///   root is turned off again.
/// Viewables therefore need no menu/camera wiring of their own. No per-frame work.
/// </summary>
[DisallowMultipleComponent]
public class ShowcaseViewer : MonoBehaviour
{
    [Header("Menu")]
    [Tooltip("Shown while nothing is viewed.")]
    [SerializeField] GameObject menu;

    [Header("View")]
    [Tooltip("ViewControl: enabled while viewing; its OnExitRequested should call Close.")]
    [SerializeField] SceneViewController view;
    [Tooltip("Virtual camera of the View (VCam - View). Turned off only after the viewable has hidden, so the camera stays while it fades.")]
    [SerializeField] GameObject viewCamera;
    [Tooltip("Turned on with the view and off as soon as it closes (toolbar, part interaction...).")]
    [SerializeField] GameObject[] viewObjects;

    [Header("Events")]
    public UnityEvent<ShowcaseViewable> OnOpened;
    [Tooltip("Back was pressed: the viewable is about to hide.")]
    public UnityEvent OnClosing;
    public UnityEvent OnClosed;

    public static ShowcaseViewer Instance { get; private set; }

    /// <summary>What is open (or still hiding after Close).</summary>
    public ShowcaseViewable Current { get; private set; }
    public bool IsOpen => Current != null && !closing;

    bool closing;
    HologramReveal hidingReveal;
    UnityAction hideCompleteHandler;   // cached: no allocation per close

    #region PUBLIC
    public void Open(ShowcaseViewable viewable)
    {
        if (viewable == null || ReferenceEquals(viewable, Current) && !closing) return;

        // Something still open or hiding: drop it straight away.
        if (Current != null) Finish();

        Current = viewable;
        if (view != null)
        {
            view.FocusTarget = viewable.FocusTarget;
            view.SetStartViewpoint(viewable.Viewpoint, viewable.ViewpointPivotDistance);
        }

        // Root first: if it came on after Show, the reveal's Awake (Start Hidden) would cancel the Show.
        if (viewable.Root != null) viewable.Root.SetActive(true);
        if (viewable.Reveal != null) viewable.Reveal.Show();

        if (menu != null) menu.SetActive(false);
        // ViewControl after the focus/viewpoint: it resets the view when enabled.
        if (view != null) view.gameObject.SetActive(true);
        if (viewCamera != null) viewCamera.SetActive(true);
        SetViewObjects(true);

        viewable.NotifyOpened();
        OnOpened?.Invoke(viewable);
    }

    /// <summary>Leaves the View: hides the open viewable, then returns to the menu.</summary>
    public void Close()
    {
        if (Current == null || closing) return;
        closing = true;
        Current.NotifyClosing();
        OnClosing?.Invoke();

        if (view != null) view.gameObject.SetActive(false);
        SetViewObjects(false);

        HologramReveal reveal = Current.Reveal;
        if (reveal != null && reveal.isActiveAndEnabled && (reveal.Progress > 0f || reveal.IsPlaying))
        {
            hidingReveal = reveal;
            reveal.OnHideComplete.AddListener(hideCompleteHandler);
            reveal.Hide();
        }
        else
        {
            Finish();
        }
    }
    #endregion

    #region PRIVATE
    void Finish()
    {
        if (hidingReveal != null)
        {
            hidingReveal.OnHideComplete.RemoveListener(hideCompleteHandler);
            hidingReveal = null;
        }

        ShowcaseViewable finished = Current;
        Current = null;
        closing = false;

        if (finished != null) finished.NotifyClosed();
        if (finished != null && finished.Root != null) finished.Root.SetActive(false);
        if (viewCamera != null) viewCamera.SetActive(false);
        if (menu != null) menu.SetActive(true);

        OnClosed?.Invoke();
    }

    void SetViewObjects(bool active)
    {
        if (viewObjects == null) return;
        for (int i = 0; i < viewObjects.Length; i++)
        {
            if (viewObjects[i] != null) viewObjects[i].SetActive(active);
        }
    }
    #endregion

    #region UNITY
    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning($"[{nameof(ShowcaseViewer)}] More than one in the scene; \"{name}\" is ignored.", this);
            return;
        }
        Instance = this;
        hideCompleteHandler = Finish;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }
    #endregion
}
