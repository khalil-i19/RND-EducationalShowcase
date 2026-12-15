using System;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Screen-space toolbar (UXML/ViewToolbar.uxml) for <see cref="SceneViewController"/>: on-screen buttons for actions
/// whose keys browsers intercept in WebGL (Esc leaves fullscreen, Alt opens menus) or that need buttons a trackpad
/// or touch screen doesn't have (middle/right drag).
/// - Back: <see cref="SceneViewController.RequestExit"/>
/// - Orbit / Pan / Look: what a plain left drag does (click the selected one again to turn it off)
/// - - / +: zoom out / in
/// - Frame: frame the focus target
/// Add this document to the controller's Pointer Blockers so pressing a button doesn't also start a drag.
/// </summary>
[RequireComponent(typeof(UIDocument))]
public class ViewToolbar : MonoBehaviour
{
    const string SelectedUssClassName = "toolbar-button--selected";

    [SerializeField] UIDocument document;
    [SerializeField] SceneViewController controller;

    Button backButton, orbitButton, panButton, lookButton, zoomOutButton, zoomInButton, frameButton;
    bool bound;

    #region PRIVATE
    void Bind()
    {
        Unbind();
        if (controller == null) return;

        if (document == null) document = GetComponent<UIDocument>();
        VisualElement root = document != null ? document.rootVisualElement : null;
        if (root == null) return;

        // The document spans the screen: only the bar itself should catch the pointer.
        root.pickingMode = PickingMode.Ignore;

        backButton = root.Q<Button>("view-back");
        orbitButton = root.Q<Button>("tool-orbit");
        panButton = root.Q<Button>("tool-pan");
        lookButton = root.Q<Button>("tool-look");
        zoomOutButton = root.Q<Button>("view-zoom-out");
        zoomInButton = root.Q<Button>("view-zoom-in");
        frameButton = root.Q<Button>("view-frame");

        // Pointer-only: keyboard focus navigation would move between buttons on WASD/arrows, which move the view.
        root.Query<Button>().ForEach(DisableFocus);

        Register(backButton, controller.RequestExit);
        Register(orbitButton, SelectOrbit);
        Register(panButton, SelectPan);
        Register(lookButton, SelectLook);
        Register(zoomOutButton, controller.ZoomOut);
        Register(zoomInButton, controller.ZoomIn);
        Register(frameButton, controller.FrameSmooth);

        controller.LeftDragToolChanged += RefreshTools;
        RefreshTools(controller.CurrentLeftDragTool);
        bound = true;

        // The toolbar is shown by turning its GameObject on, which rebuilds the tree and binds again.
        root.Query<AnimatedPanel>().ForEach(PlayReveal);
    }

    void Unbind()
    {
        if (!bound) return;

        Unregister(backButton, controller.RequestExit);
        Unregister(orbitButton, SelectOrbit);
        Unregister(panButton, SelectPan);
        Unregister(lookButton, SelectLook);
        Unregister(zoomOutButton, controller.ZoomOut);
        Unregister(zoomInButton, controller.ZoomIn);
        Unregister(frameButton, controller.FrameSmooth);

        controller.LeftDragToolChanged -= RefreshTools;
        bound = false;
    }

    static void PlayReveal(AnimatedPanel panel) => panel.Play();

    static void DisableFocus(Button button) => button.focusable = false;

    static void Register(Button button, Action action)
    {
        if (button != null) button.clicked += action;
    }

    static void Unregister(Button button, Action action)
    {
        if (button != null) button.clicked -= action;
    }

    void SelectOrbit() => Toggle(SceneViewController.LeftDragTool.Orbit);
    void SelectPan() => Toggle(SceneViewController.LeftDragTool.Pan);
    void SelectLook() => Toggle(SceneViewController.LeftDragTool.Look);

    void Toggle(SceneViewController.LeftDragTool tool)
    {
        controller.SetLeftDragTool(controller.CurrentLeftDragTool == tool ? SceneViewController.LeftDragTool.None : tool);
    }

    void RefreshTools(SceneViewController.LeftDragTool tool)
    {
        orbitButton?.EnableInClassList(SelectedUssClassName, tool == SceneViewController.LeftDragTool.Orbit);
        panButton?.EnableInClassList(SelectedUssClassName, tool == SceneViewController.LeftDragTool.Pan);
        lookButton?.EnableInClassList(SelectedUssClassName, tool == SceneViewController.LeftDragTool.Look);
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
