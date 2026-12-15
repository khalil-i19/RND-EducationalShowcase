using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UIElements;

/// <summary>
/// Screen-space confirmation prompt (UXML/ConfirmDialog.uxml). Hidden until <see cref="Show(string, string, Action, Action)"/>.
/// Put it on a UIDocument using the screen-space PanelSettings, with a sorting order above other screen documents.
/// </summary>
[RequireComponent(typeof(UIDocument))]
public class ConfirmDialog : MonoBehaviour
{
    [SerializeField] UIDocument document;

    [Header("Default text (used by the parameterless Show)")]
    [SerializeField] string title = "Are you sure?";
    [SerializeField, TextArea] string message = "";
    [SerializeField] string confirmText = "Yes";
    [SerializeField] string cancelText = "No";

    [Header("Events")]
    public UnityEvent OnConfirmed;
    public UnityEvent OnCancelled;

    VisualElement overlay;
    AnimatedPanel dialog;
    Label titleLabel;
    Label messageLabel;
    Button confirmButton;
    Button cancelButton;

    Action pendingConfirm;
    Action pendingCancel;

    public bool IsOpen => overlay != null && !overlay.ClassListContains("hidden");

    #region PUBLIC
    /// <summary>Opens the dialog with the text set in the inspector.</summary>
    public void Show() => Show(title, message, null, null);

    /// <summary>Opens the dialog. The callbacks run once, after the matching UnityEvent.</summary>
    public void Show(string dialogTitle, string dialogMessage, Action onConfirm, Action onCancel)
    {
        if (overlay == null) Bind();
        if (overlay == null) return;

        titleLabel.text = dialogTitle;
        messageLabel.text = dialogMessage;
        messageLabel.EnableInClassList("hidden", string.IsNullOrEmpty(dialogMessage));
        confirmButton.text = confirmText;
        cancelButton.text = cancelText;

        pendingConfirm = onConfirm;
        pendingCancel = onCancel;
        overlay.RemoveFromClassList("hidden");
        dialog?.Play();
    }

    public void Hide()
    {
        pendingConfirm = null;
        pendingCancel = null;
        overlay?.AddToClassList("hidden");
        dialog?.Complete();
    }
    #endregion

    #region PRIVATE
    void Bind()
    {
        if (document == null) document = GetComponent<UIDocument>();
        VisualElement root = document != null ? document.rootVisualElement : null;
        if (root == null) return;

        overlay = root.Q<VisualElement>("dialog-overlay");
        if (overlay == null) return;

        dialog = root.Q<AnimatedPanel>("dialog");
        if (dialog != null) dialog.Backdrop = root.Q<VisualElement>("dialog-backdrop");

        titleLabel = root.Q<Label>("dialog-title");
        messageLabel = root.Q<Label>("dialog-message");
        confirmButton = root.Q<Button>("dialog-confirm");
        cancelButton = root.Q<Button>("dialog-cancel");

        // Only the overlay should catch the pointer; the document root spans the screen.
        root.pickingMode = PickingMode.Ignore;

        // Pointer-only, like the rest of the UI: no keyboard focus navigation.
        confirmButton.focusable = false;
        cancelButton.focusable = false;

        confirmButton.clicked += Confirm;
        cancelButton.clicked += Cancel;
        Hide();
    }

    void Unbind()
    {
        if (confirmButton != null) confirmButton.clicked -= Confirm;
        if (cancelButton != null) cancelButton.clicked -= Cancel;
        overlay = null;
        dialog = null;
    }

    void Confirm()
    {
        Action callback = pendingConfirm;
        Hide();
        OnConfirmed?.Invoke();
        callback?.Invoke();
    }

    void Cancel()
    {
        Action callback = pendingCancel;
        Hide();
        OnCancelled?.Invoke();
        callback?.Invoke();
    }
    #endregion

    #region UNITY
    void Reset() => document = GetComponent<UIDocument>();

    // UIDocument rebuilds its tree in its own OnEnable; Start/late binding keeps us after it.
    void OnEnable() { if (didStart) Bind(); }
    void Start() => Bind();
    void OnDisable() => Unbind();
    #endregion
}
