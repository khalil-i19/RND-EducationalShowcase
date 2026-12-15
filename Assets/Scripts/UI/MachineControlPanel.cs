using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Screen-space controls (UXML/MachineControlPanel.uxml) for <see cref="SteamTurbineMachine"/>: start/stop the engine,
/// cutaway, disassemble/assemble, and "About", which brings the description back in the <see cref="PartInfoPanel"/>.
/// Shown once the machine can be used. Updated by the machine's events only: no per-frame work.
///
/// Add this document to the Pointer Blockers of PartInteractionController and SceneViewController.
/// </summary>
[RequireComponent(typeof(UIDocument))]
public class MachineControlPanel : MonoBehaviour
{
    const string SelectedUssClassName = "toolbar-button--selected";
    const string HiddenUssClassName = "hidden";

    [SerializeField] UIDocument document;
    [SerializeField] SteamTurbineMachine machine;
    [SerializeField] PartInfoPanel infoPanel;

    AnimatedPanel panel;
    Label titleLabel, statusLabel;
    Button aboutButton, engineButton, cutawayButton, assemblyButton;
    bool bound;

    #region PRIVATE
    void Bind()
    {
        Unbind();
        if (machine == null) return;

        if (document == null) document = GetComponent<UIDocument>();
        VisualElement root = document != null ? document.rootVisualElement : null;
        panel = root?.Q<AnimatedPanel>("machine-control");
        if (panel == null) return;

        // The document spans the screen: only the panel should catch the pointer.
        root.pickingMode = PickingMode.Ignore;

        titleLabel = root.Q<Label>("machine-title");
        statusLabel = root.Q<Label>("machine-status");
        aboutButton = root.Q<Button>("machine-about");
        engineButton = root.Q<Button>("machine-engine");
        cutawayButton = root.Q<Button>("machine-cutaway");
        assemblyButton = root.Q<Button>("machine-assembly");

        // Pointer-only, like the rest of the UI: WASD would otherwise move focus instead of the camera.
        root.Query<Button>().ForEach(button => button.focusable = false);

        aboutButton.clicked += ShowAbout;
        engineButton.clicked += machine.ToggleEngine;
        cutawayButton.clicked += machine.ToggleCutaway;
        assemblyButton.clicked += machine.ToggleAssembly;
        machine.Changed += Refresh;
        bound = true;
        Refresh();
    }

    void Unbind()
    {
        if (!bound) return;
        aboutButton.clicked -= ShowAbout;
        engineButton.clicked -= machine.ToggleEngine;
        cutawayButton.clicked -= machine.ToggleCutaway;
        assemblyButton.clicked -= machine.ToggleAssembly;
        machine.Changed -= Refresh;
        bound = false;
    }

    void ShowAbout()
    {
        if (infoPanel != null) infoPanel.ShowOverview();
    }

    void Refresh()
    {
        bool available = machine.Current != SteamTurbineMachine.State.Unavailable;
        bool appearing = available && panel.ClassListContains(HiddenUssClassName);
        panel.EnableInClassList(HiddenUssClassName, !available);
        if (!available) return;
        if (appearing) panel.Play();

        titleLabel.text = machine.Viewable.Title;
        statusLabel.text = GetStatus();

        engineButton.text = machine.IsEngineOn ? "Stop engine" : "Start engine";
        engineButton.EnableInClassList(SelectedUssClassName, machine.IsEngineOn);
        engineButton.SetEnabled(machine.CanToggleEngine);

        cutawayButton.text = machine.IsCutawayOpen ? "Close cutaway" : "Cutaway";
        cutawayButton.EnableInClassList(SelectedUssClassName, machine.IsCutawayOpen);
        cutawayButton.SetEnabled(machine.CanToggleCutaway);

        assemblyButton.text = machine.IsTakenApart ? "Assemble" : "Disassemble";
        assemblyButton.EnableInClassList(SelectedUssClassName, machine.IsTakenApart);
        assemblyButton.SetEnabled(machine.CanToggleAssembly);
    }

    string GetStatus()
    {
        bool open = machine.IsCutawayOpen;
        switch (machine.Current)
        {
            case SteamTurbineMachine.State.Starting:
                return open ? "Starting: follow the steam" : "Starting: open the cutaway to look inside";
            case SteamTurbineMachine.State.Running:
                return open ? "Running" : "Running: open the cutaway to look inside";
            case SteamTurbineMachine.State.Stopping:
                return machine.IsTakenApart ? "Stopping before disassembly" : "Stopping";
            case SteamTurbineMachine.State.Disassembling:
                return machine.CurrentStep != null ? "Removing: " + machine.CurrentStep : "Disassembling";
            case SteamTurbineMachine.State.Disassembled:
                return "Disassembled: click a part to learn about it";
            case SteamTurbineMachine.State.Assembling:
                return machine.CurrentStep != null ? "Fitting: " + machine.CurrentStep : "Assembling";
            default:
                return "Stopped";
        }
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
