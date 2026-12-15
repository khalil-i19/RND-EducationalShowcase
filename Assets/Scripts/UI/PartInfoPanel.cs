using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Screen-space side panel (UXML/PartInfoPanel.uxml) showing the name, category and description of the
/// <see cref="InteractablePart"/> selected through <see cref="PartInteractionController"/>.
///
/// With nothing selected it shows the overview of the open <see cref="ShowcaseViewable"/> (if it has one). Closing the
/// panel keeps it closed until another part is selected or <see cref="ShowOverview"/> is called.
///
/// Opening plays the <see cref="AnimatedPanel"/> reveal. The rest uses the project's TweenPlayer (optional; instant without):
/// - <see cref="hideTween"/>: played when it closes; the panel is set to display: none once it reports OnAllComplete.
/// Selecting another part while the panel is open changes the texts in place (<see cref="LabelTransition"/>): only the
/// ones that differ fade over, and the panel glides to its new size.
/// Use explicit Value end points in that tween, so an interrupted hide restarts from a known state.
/// Prefabs/UI/PartInfoPanel.prefab has it set up.
///
/// Add this document to the Pointer Blockers of PartInteractionController and SceneViewController, so clicks on the
/// panel neither deselect the part nor drag the camera.
/// </summary>
[RequireComponent(typeof(UIDocument))]
public class PartInfoPanel : MonoBehaviour
{
    [SerializeField] UIDocument document;
    [SerializeField] PartInteractionController controller;
    [Tooltip("Optional: shows the overview of whatever it opens.")]
    [SerializeField] ShowcaseViewer viewer;

    [Header("Tween (optional)")]
    [SerializeField] TweenPlayer hideTween;

    [Header("Text")]
    [Tooltip("Shown when a part has no category.")]
    [SerializeField] string defaultCategory = "Part";
    [Tooltip("Shown when a part has no description.")]
    [SerializeField, TextArea] string emptyDescription = "No description yet.";

    AnimatedPanel panel;
    Label categoryLabel;
    Label nameLabel;
    Label descriptionLabel;
    ScrollView descriptionScroll;
    LabelTransition categoryText, nameText, descriptionText;
    bool hasDescription;
    Button closeButton;

    ShowcaseViewable overview;
    bool overviewDismissed;
    bool isOpen;
    bool bound;

    public bool IsOpen => isOpen;

    #region PUBLIC
    /// <summary>Shows the part's info, opening the panel if needed. Null closes it.</summary>
    public void Show(InteractablePart part)
    {
        if (part == null)
        {
            Hide();
            return;
        }
        Show(part.PartName, part.Category, part.Description);
    }

    /// <summary>Back to the overview of the open viewable, also after the panel was closed. Deselects the part.</summary>
    public void ShowOverview()
    {
        if (overview == null) return;
        overviewDismissed = false;
        if (controller != null && controller.Selected != null) controller.Deselect();   // shows it
        else Show(overview.Title, overview.Category, overview.Description);
    }

    void Show(string title, string category, string description)
    {
        if (!bound) Bind();
        if (panel == null) return;

        bool wasOpen = isOpen;
        Fill(title, category, description, animate: wasOpen);

        if (!wasOpen)
        {
            isOpen = true;
            panel.RemoveFromClassList("hidden");
            // Undo what an earlier hide left on the panel (faded out, moved aside).
            if (hideTween != null) hideTween.Stop();
            panel.Play();
        }
    }

    public void Hide()
    {
        if (!isOpen) return;
        isOpen = false;

        if (hideTween != null) Restart(hideTween);
        else panel?.AddToClassList("hidden");
    }

    /// <summary>Close button: deselects the part, which closes the panel through the controller.</summary>
    public void Close()
    {
        overviewDismissed = true;
        if (controller != null && controller.Selected != null) controller.Deselect();
        else Hide();
    }
    #endregion

    #region PRIVATE
    void Fill(string title, string category, string description, bool animate)
    {
        if (string.IsNullOrEmpty(category)) category = defaultCategory;
        categoryLabel.EnableInClassList("hidden", string.IsNullOrEmpty(category));
        hasDescription = !string.IsNullOrEmpty(description);
        if (!hasDescription) description = emptyDescription;

        if (animate)
        {
            categoryText.Set(category);
            nameText.Set(title);
            descriptionText.Set(description);
        }
        else
        {
            categoryText.SetImmediate(category);
            nameText.SetImmediate(title);
            descriptionText.SetImmediate(description);
        }
    }

    // Together with the new description, while it is invisible.
    void OnDescriptionSwapped()
    {
        descriptionLabel.EnableInClassList("part-info__description--empty", !hasDescription);
        // Start reading from the top.
        if (descriptionScroll != null) descriptionScroll.scrollOffset = Vector2.zero;
    }

    static void Restart(TweenPlayer player)
    {
        if (player == null) return;
        player.Stop(); // jumps every item to its start value, so there is no one-frame flash of the old state
        player.Play();
    }

    void OnHideTweenComplete()
    {
        // A Show() during the hide tween wins.
        if (!isOpen) panel?.AddToClassList("hidden");
    }

    void OnSelectionChanged(InteractablePart part)
    {
        if (part == null && overview != null && !overviewDismissed) ShowOverview();
        else Show(part);
    }

    void OnViewableOpened(ShowcaseViewable viewable)
    {
        overview = viewable != null && viewable.HasOverview ? viewable : null;
        overviewDismissed = false;
        if (controller == null || controller.Selected == null) ShowOverview();
    }

    void OnViewableClosing()
    {
        overview = null;
        if (controller == null || controller.Selected == null) Hide();
    }

    void Bind()
    {
        Unbind();

        if (document == null) document = GetComponent<UIDocument>();
        VisualElement root = document != null ? document.rootVisualElement : null;
        if (root == null) return;

        panel = root.Q<AnimatedPanel>("part-info-panel");
        if (panel == null) return;

        categoryLabel = root.Q<Label>("part-info-category");
        nameLabel = root.Q<Label>("part-info-name");
        descriptionLabel = root.Q<Label>("part-info-description");
        descriptionScroll = root.Q<ScrollView>("part-info-scroll");
        closeButton = root.Q<Button>("part-info-close");

        categoryText = new LabelTransition(categoryLabel);
        nameText = new LabelTransition(nameLabel);
        descriptionText = new LabelTransition(descriptionLabel, OnDescriptionSwapped);

        // Only the panel should catch the pointer; the document root spans the screen.
        root.pickingMode = PickingMode.Ignore;

        if (closeButton != null)
        {
            // Pointer-only, like the rest of the UI: WASD would otherwise move focus instead of the camera.
            closeButton.focusable = false;
            closeButton.clicked += Close;
        }

        if (hideTween != null) hideTween.OnAllComplete.AddListener(OnHideTweenComplete);
        if (controller != null) controller.SelectionChanged += OnSelectionChanged;
        if (viewer != null)
        {
            viewer.OnOpened.AddListener(OnViewableOpened);
            viewer.OnClosing.AddListener(OnViewableClosing);
            viewer.OnClosed.AddListener(OnViewableClosing);
        }
        bound = true;

        // (Re)built tree: reflect the current state without animating.
        isOpen = false;
        panel.AddToClassList("hidden");
        if (controller != null && controller.Selected != null) Show(controller.Selected);
        else if (overview != null && !overviewDismissed) ShowOverview();
    }

    void Unbind()
    {
        if (!bound) return;

        if (closeButton != null) closeButton.clicked -= Close;
        if (hideTween != null) hideTween.OnAllComplete.RemoveListener(OnHideTweenComplete);
        if (controller != null) controller.SelectionChanged -= OnSelectionChanged;
        if (viewer != null)
        {
            viewer.OnOpened.RemoveListener(OnViewableOpened);
            viewer.OnClosing.RemoveListener(OnViewableClosing);
            viewer.OnClosed.RemoveListener(OnViewableClosing);
        }

        panel = null;
        bound = false;
    }
    #endregion

    #region UNITY
    void Reset() => document = GetComponent<UIDocument>();

    // UIDocument (re)builds its tree in its own OnEnable: bind from Start, and on later re-enables.
    void OnEnable() { if (didStart) Bind(); }
    void Start() => Bind();
    void OnDisable() => Unbind();
    #endregion
}
