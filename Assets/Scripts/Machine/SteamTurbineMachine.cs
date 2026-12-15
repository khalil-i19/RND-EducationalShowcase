using System;
using UnityEngine;

/// <summary>
/// The steam turbine as one machine: start/stop the engine (rotor + steam), open the casing (cutaway), take it apart
/// and put it together. Decides what may happen when and resets everything whenever the turbine is opened or left.
/// The motion itself is in <see cref="RotorSpin"/>, <see cref="FlowSequence"/>, <see cref="CutawayView"/> and
/// <see cref="DisassemblySequence"/>; buttons are in MachineControlPanel.
///
/// - Available once the reveal has finished, until Back is pressed.
/// - Disassembling a running machine stops it first, closes the cutaway, and starts when the rotor stands still.
///   Parts can't be selected from that moment on until everything lies still (DisassemblySequence does the rest).
/// - The engine and the cutaway are only for the assembled machine.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("Showcase/Machine/Steam Turbine Machine")]
public class SteamTurbineMachine : MonoBehaviour
{
    public enum State { Unavailable, Stopped, Starting, Running, Stopping, Disassembling, Disassembled, Assembling }

    [SerializeField] ShowcaseViewable viewable;
    [SerializeField] RotorSpin rotor;
    [SerializeField] FlowSequence steam;
    [SerializeField] CutawayView cutaway;
    [SerializeField] DisassemblySequence disassembly;

    [Header("View")]
    [SerializeField] SceneViewController view;

    bool disassembleWhenStopped;

    /// <summary>State, cutaway or current step changed. Raised on changes only, never per frame.</summary>
    public event Action Changed;

    public State Current { get; private set; } = State.Unavailable;
    /// <summary>The part being moved right now, or null.</summary>
    public string CurrentStep { get; private set; }
    public ShowcaseViewable Viewable => viewable;

    /// <summary>Turned on (also while starting up).</summary>
    public bool IsEngineOn => Current == State.Starting || Current == State.Running;
    public bool IsCutawayOpen => cutaway != null && cutaway.IsOpen;
    /// <summary>Apart, or on the way there.</summary>
    public bool IsTakenApart => Current == State.Disassembling || Current == State.Disassembled || disassembleWhenStopped;

    public bool CanToggleEngine => !disassembleWhenStopped && (IsEngineOn || Current == State.Stopped || Current == State.Stopping);
    public bool CanToggleCutaway => CanToggleEngine;
    public bool CanToggleAssembly => Current != State.Unavailable;

    #region PUBLIC
    public void ToggleEngine()
    {
        if (!CanToggleEngine) return;
        SetEngine(!IsEngineOn);
    }

    public void ToggleCutaway()
    {
        if (!CanToggleCutaway || cutaway == null) return;
        cutaway.SetOpen(!cutaway.IsOpen);
        Changed?.Invoke();
    }

    /// <summary>Takes the machine apart or puts it back together. Can be reversed at any moment.</summary>
    public void ToggleAssembly()
    {
        if (!CanToggleAssembly) return;

        if (disassembleWhenStopped)
        {
            // Changed their mind while it was still coasting down.
            SetDisassembleWhenStopped(false);
            Changed?.Invoke();
        }
        else if (IsTakenApart)
        {
            SetState(State.Assembling);
            disassembly.Assemble();
        }
        else if (Current == State.Assembling || Current == State.Stopped)
        {
            BeginDisassembly();
        }
        else
        {
            SetDisassembleWhenStopped(true);
            cutaway.SetOpen(false);
            SetEngine(false);
        }
    }
    #endregion

    #region PRIVATE
    void SetEngine(bool on)
    {
        rotor.Spin(on);
        steam.Flow(on);
        SetState(on ? State.Starting : State.Stopping);
    }

    void BeginDisassembly()
    {
        cutaway.SetOpen(false);
        disassembly.Disassemble();
        SetDisassembleWhenStopped(false);
        SetState(State.Disassembling);
        // Make room for the parts that will lie around the machine.
        if (view != null) view.FocusOn(disassembly.SpreadBounds, 0.1f);
    }

    void OnStepChanged(string label)
    {
        CurrentStep = label;
        if (label != null) Changed?.Invoke();   // the end is reported by Completed
    }

    void OnAssemblyCompleted(bool disassembled)
    {
        SetState(disassembled ? State.Disassembled : State.Stopped);
        if (!disassembled && view != null) view.FrameSmooth();
    }

    void SetDisassembleWhenStopped(bool value)
    {
        disassembleWhenStopped = value;
        PartInteractionController.SetSuspended(this, value);
    }

    void SetState(State state)
    {
        Current = state;
        Changed?.Invoke();
    }

    void OnRevealed()
    {
        if (Current == State.Unavailable) SetState(State.Stopped);
    }

    void OnClosing()
    {
        SetDisassembleWhenStopped(false);
        CurrentStep = null;
        // The reveal hides the machine as it stands, parts on the ground included.
        disassembly.Stop();
        steam.ResetInstant();
        cutaway.ResetInstant();
        rotor.Spin(false);
        if (viewable.Reveal != null) viewable.Reveal.RecalculateBounds();
        SetState(State.Unavailable);
    }

    void OnClosed()
    {
        OnClosing();
        // Rotor first: it goes back to where it started, then everything to where it was built.
        rotor.ResetInstant();
        disassembly.ResetInstant();
        if (viewable.Reveal != null) viewable.Reveal.RecalculateBounds();
    }
    #endregion

    #region UNITY
    void OnEnable()
    {
        viewable.Closing += OnClosing;
        viewable.Closed += OnClosed;
        disassembly.StepChanged += OnStepChanged;
        disassembly.Completed += OnAssemblyCompleted;
        if (viewable.Reveal != null) viewable.Reveal.OnShowComplete.AddListener(OnRevealed);
        else viewable.Opened += OnRevealed;
    }

    void OnDisable()
    {
        SetDisassembleWhenStopped(false);
        viewable.Closing -= OnClosing;
        viewable.Closed -= OnClosed;
        viewable.Opened -= OnRevealed;
        disassembly.StepChanged -= OnStepChanged;
        disassembly.Completed -= OnAssemblyCompleted;
        if (viewable.Reveal != null) viewable.Reveal.OnShowComplete.RemoveListener(OnRevealed);
    }

    void Update()
    {
        if (Current == State.Starting)
        {
            if (rotor.IsAtFullSpeed && steam.IsFull) SetState(State.Running);
        }
        else if (Current == State.Stopping && rotor.IsStopped && steam.IsEmpty)
        {
            if (disassembleWhenStopped) BeginDisassembly();
            else SetState(State.Stopped);
        }
    }
    #endregion
}
