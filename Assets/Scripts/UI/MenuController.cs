using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UIElements;

/// <summary>
/// Drives the world-space menu (UXML/Menu.uxml):
/// - Pages are the elements with the <c>menu-page</c> class; only one is shown at a time.
/// - A <see cref="MenuButton"/> with <c>target-page</c> opens that page ("back" returns to the previous one).
/// - The button named <see cref="exitButtonName"/> asks for confirmation through a screen-space <see cref="ConfirmDialog"/>.
/// - Any other MenuButton is an item: its name is looked up in <see cref="items"/> and that entry's event is invoked.
/// Handlers are registered once per tree build (no per-frame work or allocations).
/// </summary>
[RequireComponent(typeof(UIDocument))]
public class MenuController : MonoBehaviour
{
    [Serializable]
    public class MenuItem
    {
        [Tooltip("Name of the MenuButton in the UXML.")]
        public string buttonName;
        public UnityEvent onSelected;
    }

    const string PageUssClassName = "menu-page";
    const string HiddenUssClassName = "hidden";

    [SerializeField] UIDocument document;
    [SerializeField] string startPage = "page-categories";

    [Header("Items")]
    [SerializeField] List<MenuItem> items = new List<MenuItem>();

    [Header("Exit")]
    [SerializeField] string exitButtonName = "button-exit";
    [SerializeField] ConfirmDialog exitDialog;
    [SerializeField] string exitTitle = "Exit the showcase?";
    [SerializeField, TextArea] string exitMessage = "Any progress in the current session will be lost.";
    [Tooltip("Calls Application.Quit after OnExitConfirmed. Has no effect in the editor or in WebGL builds (a browser tab can't be closed by the page): use OnExitConfirmed there.")]
    [SerializeField] bool quitApplicationOnExit = true;
    public UnityEvent OnExitConfirmed;

    [Header("Navigation")]
    public UnityEvent<string> OnPageChanged;

    readonly List<VisualElement> pages = new List<VisualElement>();
    readonly Stack<string> history = new Stack<string>();
    readonly List<(MenuButton button, Action handler)> boundButtons = new List<(MenuButton, Action)>();

    VisualElement root;

    public string CurrentPage { get; private set; }

    #region PUBLIC
    /// <summary>Shows the page called <paramref name="pageName"/>, remembering the current one for "back".</summary>
    public void OpenPage(string pageName)
    {
        if (string.IsNullOrEmpty(pageName) || pageName == CurrentPage) return;
        if (!string.IsNullOrEmpty(CurrentPage)) history.Push(CurrentPage);
        ShowPage(pageName);
    }

    /// <summary>Returns to the previous page (no-op on the first page).</summary>
    public void Back()
    {
        if (history.Count > 0) ShowPage(history.Pop());
    }

    /// <summary>Clears the history and returns to <see cref="startPage"/>.</summary>
    public void ResetToStart()
    {
        history.Clear();
        ShowPage(startPage);
    }

    /// <summary>Opens the exit confirmation (or exits straight away if no dialog is assigned).</summary>
    public void RequestExit()
    {
        if (exitDialog == null)
        {
            Exit();
            return;
        }

        SetInteractable(false);
        exitDialog.Show(exitTitle, exitMessage, Exit, () => SetInteractable(true));
    }

    /// <summary>Blocks or restores input on the world-space menu (disabled buttons are dimmed by Menu.uss).</summary>
    public void SetInteractable(bool interactable) => root?.SetEnabled(interactable);
    #endregion

    #region PRIVATE
    void ShowPage(string pageName)
    {
        bool found = false;
        for (int i = 0; i < pages.Count; i++)
        {
            bool show = pages[i].name == pageName;
            pages[i].EnableInClassList(HiddenUssClassName, !show);
            found |= show;
        }

        if (!found)
        {
            Debug.LogWarning($"[{nameof(MenuController)}] No element with class \"{PageUssClassName}\" is named \"{pageName}\".", this);
            return;
        }

        CurrentPage = pageName;
        OnPageChanged?.Invoke(pageName);
    }

    void Exit()
    {
        SetInteractable(true);
        OnExitConfirmed?.Invoke();

        if (quitApplicationOnExit)
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#elif !UNITY_WEBGL
            Application.Quit();
#endif
        }
    }

    void HandleClick(MenuButton button)
    {
        if (!string.IsNullOrEmpty(button.targetPage))
        {
            if (button.targetPage == MenuButton.BackPage) Back();
            else OpenPage(button.targetPage);
            return;
        }

        if (button.name == exitButtonName)
        {
            RequestExit();
            return;
        }

        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].buttonName == button.name)
            {
                items[i].onSelected?.Invoke();
                return;
            }
        }

        Debug.LogWarning($"[{nameof(MenuController)}] MenuButton \"{button.name}\" has no target page and no item entry.", this);
    }

    void Bind()
    {
        Unbind();

        if (document == null) document = GetComponent<UIDocument>();
        root = document != null ? document.rootVisualElement : null;
        if (root == null) return;

        root.Query<VisualElement>(className: PageUssClassName).ToList(pages);

        // One handler per button, created once per tree build.
        root.Query<MenuButton>().ForEach(button =>
        {
            Action handler = () => HandleClick(button);
            button.clicked += handler;
            boundButtons.Add((button, handler));
        });

        // Back to where the user was (e.g. the menu GameObject was switched off and on again), else the start page.
        if (!string.IsNullOrEmpty(CurrentPage) && HasPage(CurrentPage)) ShowPage(CurrentPage);
        else ResetToStart();
    }

    bool HasPage(string pageName)
    {
        for (int i = 0; i < pages.Count; i++)
            if (pages[i].name == pageName) return true;
        return false;
    }

    void Unbind()
    {
        for (int i = 0; i < boundButtons.Count; i++)
            boundButtons[i].button.clicked -= boundButtons[i].handler;

        boundButtons.Clear();
        pages.Clear();
        root = null;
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
