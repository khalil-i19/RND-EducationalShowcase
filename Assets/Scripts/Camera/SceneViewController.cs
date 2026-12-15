using System;
using Innoveam;
using Innoveam.Modules.CameraSystem;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UIElements;

/// <summary>
/// Unity Scene-view style camera control, built on Innoveam-Framework's <see cref="CameraOrbit"/> (orbit, zoom, inertia)
/// and <see cref="CameraPan"/> (pan, inertia). Put all three on the same pivot GameObject; the orbit's target camera
/// (e.g. a transform followed by a Cinemachine camera) sits at <c>pivot - pivot.forward * zoomLevel</c>.
///
/// Controls (as in the Scene view):
/// - Alt + Left drag: orbit around the pivot
/// - Middle drag: pan
/// - Right drag: look around (camera turns in place); while held, scroll = fly speed
/// - WASD/QE: fly, Shift = faster (only while right drag is held, unless <see cref="flyWithoutDrag"/>)
/// - Alt + Right drag, or scroll: zoom
/// - F: frame <see cref="focusTarget"/>
/// - <see cref="exitKey"/>: <see cref="OnExitRequested"/>
/// - Left drag (no Alt): the selected <see cref="LeftDragTool"/>, like the Scene view's View tool
///
/// Touch (Input System <see cref="Touchscreen"/>):
/// - One finger drag: the selected <see cref="LeftDragTool"/> (as a plain left drag)
/// - Two fingers: drag = pan, pinch = zoom
/// A gesture that starts on a pointer blocker belongs to the UI. After a two-finger gesture, the remaining finger does
/// nothing until all fingers are lifted (so lifting one finger of a pinch doesn't orbit). Mouse input is ignored while
/// fingers are down and briefly after, because browsers send emulated mouse events for touches.
///
/// Every keyboard action also has a public method (<see cref="RequestExit"/>, <see cref="FrameSmooth"/>,
/// <see cref="ZoomIn"/>, <see cref="SetLeftDragTool(LeftDragTool)"/>), so on-screen buttons (ViewToolbar) can replace keys
/// that browsers intercept in WebGL (Esc leaves fullscreen, Alt opens menus).
///
/// Target constraint (<see cref="constrainToTarget"/>): the camera's centre line always passes through the focus target's
/// bounds, so the target can't leave the view. The pivot (what the camera looks at and orbits around) is kept inside the
/// bounds: orbit and zoom only move the camera around it, pan is clamped at the bounds, and look/fly keep the camera
/// where it is and slide the pivot along the centre line, refusing a step whose centre line would miss the target.
/// Zoom-out is capped at <see cref="maxDistanceFactor"/> x the framing distance.
///
/// Input is read through the Input System, because the project has the legacy Input Manager disabled (Innoveam's
/// MouseKeyController reads UnityEngine.Input and can't be used here). One InputEntry is reused: no per-frame allocations.
/// </summary>
// After CameraOrbit/CameraPan (default order 0): their inertia has moved the pivot by the time the constraint runs,
// and the camera is placed from the final pivot before Cinemachine reads it in LateUpdate.
[DefaultExecutionOrder(100)]
[DisallowMultipleComponent]
public class SceneViewController : MonoBehaviour
{
    enum DragMode { None, Orbit, Pan, Look, Zoom }

    /// <summary>What a plain left drag does.</summary>
    public enum LeftDragTool { None, Orbit, Pan, Look }

    [Header("Innoveam rig (on this pivot)")]
    [SerializeField] CameraOrbit orbit;
    [Tooltip("Pan Type should be Camera, so panning follows the view plane like the Scene view.")]
    [SerializeField] CameraPan pan;

    [Header("Focus")]
    [SerializeField] Transform focusTarget;
    [Tooltip("Frame the focus target instantly when this object is enabled.")]
    [SerializeField] bool frameOnEnable = true;
    [Tooltip("Vertical field of view of the camera, used to fit the target when framing.")]
    [SerializeField, Range(1f, 179f)] float frameFieldOfView = 60f;
    [Tooltip("Extra room around the target when framing (1 = bounding sphere touches the view).")]
    [SerializeField, Min(1f)] float framePadding = 1.3f;
    [SerializeField, Min(0.01f)] float frameDuration = 0.35f;
    [Tooltip("Seconds to move to a selected part (FocusOn).")]
    [SerializeField, Min(0.01f)] float focusDuration = 0.7f;

    [Header("Sensitivity")]
    [Tooltip("Mouse deltas are scaled to this screen height, so speed doesn't depend on resolution (as MouseKeyController.ReferenceRes).")]
    [SerializeField, Min(1)] int referenceResolution = 720;
    [Tooltip("Degrees per reference pixel when looking around.")]
    [SerializeField] float lookSensitivity = 0.2f;
    [Tooltip("Zoom per reference pixel for Alt + Right drag.")]
    [SerializeField] float dragZoomSensitivity = 0.002f;
    [Tooltip("Zoom per scroll notch, as CameraOrbit's scrollDelta (it zooms by this x half the current distance, plus its zoom damping, ~8% in total at 0.04). Only the scroll direction is used: wheel deltas differ a lot between platforms and browsers.")]
    [SerializeField] float scrollStep = 0.04f;

    [Header("Fly (WASD/QE)")]
    [Tooltip("Fly with WASD/QE at any time. Off = Scene view behaviour (only while looking with the right button).")]
    [SerializeField] bool flyWithoutDrag = true;
    [SerializeField, Min(0.01f)] float flySpeed = 3f;
    [SerializeField, Min(1f)] float flyBoost = 3f;
    [SerializeField] MinMax flySpeedLimit = new MinMax(0.1f, 50f);

    [Header("Options")]
    [Tooltip("What a plain left drag does (Alt + left drag always orbits). None = Scene view behaviour; the others avoid relying on Alt, middle or right buttons, which browsers, trackpads and touch screens may not offer.")]
    [SerializeField] LeftDragTool leftDragTool = LeftDragTool.Orbit;
    [SerializeField] Key exitKey = Key.Escape;
    [Tooltip("Screen-space documents (e.g. the view toolbar): drags and scrolls don't start while the pointer is over one of their elements.")]
    [SerializeField] UIDocument[] pointerBlockers;
    [Tooltip("Zoom factor of one ZoomIn/ZoomOut call (on-screen buttons).")]
    [SerializeField, Min(1.01f)] float buttonZoomFactor = 1.3f;

    [Header("Touch")]
    [Tooltip("Scales one-finger drags (orbit/look/pan), relative to the mouse.")]
    [SerializeField, Min(0.01f)] float touchDragSensitivity = 1f;
    [Tooltip("Scales two-finger pan, relative to a mouse pan.")]
    [SerializeField, Min(0.01f)] float touchPanSensitivity = 1f;
    [Tooltip("Pinch zoom strength: 1 = the distance follows the finger spread exactly.")]
    [SerializeField, Min(0.01f)] float pinchSensitivity = 1f;
    [Tooltip("Seconds the mouse is ignored after the last finger lifts (browsers emulate mouse events for touches).")]
    [SerializeField, Min(0f)] float mouseIgnoreAfterTouch = 0.75f;

    [Header("Target constraint")]
    [Tooltip("Keep the focus target in view: the camera always looks through its bounds.")]
    [SerializeField] bool constrainToTarget = true;
    [Tooltip("Grows the bounds the pivot must stay in, as a fraction of their size (0.1 = 10% larger). Larger lets the view drift further off the object.")]
    [SerializeField, Min(0f)] float boundsPadding = 0.1f;
    [Tooltip("Smallest half-size of those bounds, so tiny or missing targets still leave room to move.")]
    [SerializeField, Min(0.01f)] float minBoundsExtent = 0.25f;
    [Tooltip("Furthest zoom, as a multiple of the distance that frames the target (keeps it from shrinking to a dot).")]
    [SerializeField, Min(1f)] float maxDistanceFactor = 3f;

    [Header("Events")]
    public UnityEvent OnExitRequested;

    readonly InputEntry entry = new InputEntry();
    Renderer[] focusRenderers;

    DragMode drag;
    ButtonControl dragButton;
    Vector2 lastPointer;

    // Touch gesture: how many fingers it tracks (0 = none, 1, 2), which ones, and where they were last frame.
    int touchFingers;
    int touchIdA, touchIdB;
    Vector2 touchLastA, touchLastB;
    // Fingers are down but the gesture is ignored (started on the UI, or a finger was lifted from a two-finger gesture).
    bool touchIgnored;
    float mouseIgnoredUntil;

    Bounds constraintBounds;

    // Optional start pose (see SetStartViewpoint): replaces framing the target from outside.
    Transform startViewpoint;
    float startPivotDistance = 4f;

    bool framing;
    bool framingRotates;
    Quaternion frameRotationFrom;
    Quaternion frameRotationTo;
    Vector3 initialLocalPosition;
    Quaternion initialLocalRotation = Quaternion.identity;
    float initialZoom;
    float initialMinZoom;
    Vector3 frameFrom;
    Vector3 frameTo;
    float frameZoomFrom;
    float frameZoomTo;
    float frameTime;
    float frameLength;

    // Everything FocusOn visited this session: the pivot may go there even if it lies outside the focus target.
    bool hasFocusArea;
    Bounds focusArea;

    #region PUBLIC
    public Transform FocusTarget
    {
        get => focusTarget;
        set { focusTarget = value; focusRenderers = null; }
    }

    /// <summary>
    /// Starts each view session (and Frame) with the camera at <paramref name="viewpoint"/>, looking along its forward
    /// axis, e.g. inside a building, instead of framing the focus target from outside. Null = frame the target.
    /// Set it before this object is enabled (ResetView runs on enable).
    /// </summary>
    public void SetStartViewpoint(Transform viewpoint, float pivotDistance)
    {
        startViewpoint = viewpoint;
        startPivotDistance = Mathf.Max(0.1f, pivotDistance);
    }

    /// <summary>
    /// Moves the pivot to the focus target's bounds and zooms to fit them, or, with a start viewpoint, goes back to
    /// that viewpoint.
    /// </summary>
    public void Frame(bool instant)
    {
        if (orbit == null) return;
        if (startViewpoint != null)
        {
            GoToViewpoint(instant);
            return;
        }
        if (focusTarget == null) return;

        Bounds bounds = GetFocusBounds();
        float distance = GetFramingDistance(bounds);

        if (pan != null) pan.Stop();
        orbit.Stop();

        if (instant)
        {
            framing = false;
            transform.position = bounds.center;
            orbit.zoomLevel = distance;
            return;
        }

        framingRotates = false;
        StartFraming(bounds.center, distance, frameDuration);
    }

    /// <summary>
    /// Moves the camera to <paramref name="bounds"/> (e.g. a selected part) and orbits around it from then on. It turns
    /// to face the bounds and travels along that line of sight, so it needs no anchor and no knowledge of the model, and
    /// what was visible stays visible. <see cref="Frame"/> goes back to the whole target.
    /// </summary>
    /// <param name="nearClip">The camera's near clip plane: tiny parts are not approached closer than it can show.</param>
    public void FocusOn(Bounds bounds, float nearClip)
    {
        if (orbit == null || !isActiveAndEnabled) return;

        if (hasFocusArea) focusArea.Encapsulate(bounds);
        else { focusArea = bounds; hasFocusArea = true; }

        // Fit the bounding sphere in the narrower screen direction (portrait phones).
        float radius = Mathf.Max(bounds.extents.magnitude, 0.0001f);
        float halfAngle = frameFieldOfView * 0.5f * Mathf.Deg2Rad;
        float aspect = Screen.width / (float)Mathf.Max(Screen.height, 1);
        if (aspect < 1f) halfAngle = Mathf.Atan(Mathf.Tan(halfAngle) * aspect);
        float distance = Mathf.Max(radius * framePadding / Mathf.Sin(halfAngle), radius + nearClip * 2f);

        // Parts can be far smaller than the rig's closest zoom allows for: open the limits to fit (ResetView restores them).
        if (IsConstrained) UpdateConstraintBounds();
        orbit.zoomLimit = new MinMax(Mathf.Min(orbit.zoomLimit.min, distance * 0.5f), Mathf.Max(orbit.zoomLimit.max, distance));

        if (pan != null) pan.Stop();
        orbit.Stop();

        Vector3 toCenter = bounds.center - (transform.position - transform.forward * orbit.zoomLevel);
        // Camera already (nearly) at the centre: there is no direction to face, so keep the current one.
        framingRotates = toCenter.magnitude > Mathf.Max(radius * 0.1f, 0.0001f);
        if (framingRotates)
        {
            float pitch = -Mathf.Asin(Mathf.Clamp(toCenter.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
            bool vertical = new Vector2(toCenter.x, toCenter.z).sqrMagnitude < 1e-8f;
            float yaw = vertical ? transform.eulerAngles.y : Mathf.Atan2(toCenter.x, toCenter.z) * Mathf.Rad2Deg;
            frameRotationFrom = transform.rotation;
            frameRotationTo = Quaternion.Euler(Mathf.Clamp(pitch, orbit.XrotationLimit.min, orbit.XrotationLimit.max), yaw, 0f);
        }
        StartFraming(bounds.center, distance, focusDuration);
    }

    void StartFraming(Vector3 pivot, float distance, float duration)
    {
        framing = true;
        frameTime = 0f;
        frameLength = duration;
        frameFrom = transform.position;
        frameTo = pivot;
        frameZoomFrom = orbit.zoomLevel;
        frameZoomTo = distance;
    }

    /// <summary>Pivot and zoom that put the camera exactly at the start viewpoint, looking along its forward axis.</summary>
    void GoToViewpoint(bool instant)
    {
        Vector3 forward = startViewpoint.forward;
        // No roll: the orbit works in yaw/pitch.
        Quaternion rotation = Quaternion.LookRotation(forward.sqrMagnitude > 1e-6f ? forward : Vector3.forward, Vector3.up);
        Vector3 cameraPosition = startViewpoint.position;

        float distance = Mathf.Clamp(startPivotDistance, orbit.zoomLimit.min, orbit.zoomLimit.max);
        Vector3 pivot = cameraPosition + rotation * Vector3.forward * distance;
        if (IsConstrained)
        {
            // Seat the pivot inside the target's bounds on the same centre line, so the constraint doesn't move the camera.
            UpdateConstraintBounds();
            if (TryPlacePivot(cameraPosition, rotation, distance, out Vector3 seated, out float seatedDistance))
            {
                pivot = seated;
                distance = seatedDistance;
            }
        }

        if (pan != null) pan.Stop();
        orbit.Stop();

        if (instant)
        {
            framing = false;
            transform.SetPositionAndRotation(pivot, rotation);
            orbit.zoomLevel = distance;
            return;
        }

        framingRotates = true;
        frameRotationFrom = transform.rotation;
        frameRotationTo = rotation;
        StartFraming(pivot, distance, frameDuration);
    }

    public void FrameSmooth() => Frame(false);

    /// <summary>
    /// Puts the rig back to its scene pose (position, rotation, zoom) with no leftover inertia and the Orbit tool selected, then frames the focus
    /// target if <see cref="frameOnEnable"/> is set. Runs on every enable, so each view session starts the same way.
    /// </summary>
    public void ResetView()
    {
        framing = false;
        hasFocusArea = false;
        if (pan != null) pan.Stop();
        if (orbit != null)
        {
            orbit.Stop();
            orbit.zoomLimit = new MinMax(initialMinZoom, orbit.zoomLimit.max);
            orbit.zoomLevel = initialZoom;
        }

        transform.SetLocalPositionAndRotation(initialLocalPosition, initialLocalRotation);
        SetLeftDragTool(LeftDragTool.Orbit); // raises LeftDragToolChanged, so the toolbar highlight follows

        if (startViewpoint != null) GoToViewpoint(true);
        else if (frameOnEnable) Frame(true);
        SyncCamera();
    }

    /// <summary>Moves the orbit's camera transform to the rig right away, so the first rendered frame is already correct.</summary>
    void SyncCamera()
    {
        if (orbit != null && orbit.targetCamera != null)
            orbit.targetCamera.SetPositionAndRotation(transform.position - transform.forward * orbit.zoomLevel, transform.rotation);
    }

    float GetFramingDistance(Bounds bounds)
    {
        float radius = Mathf.Max(bounds.extents.magnitude, 0.01f);
        return radius * framePadding / Mathf.Sin(frameFieldOfView * 0.5f * Mathf.Deg2Rad);
    }

    /// <summary>Raised when <see cref="CurrentLeftDragTool"/> changes.</summary>
    public event Action<LeftDragTool> LeftDragToolChanged;

    public LeftDragTool CurrentLeftDragTool => leftDragTool;

    public void SetLeftDragTool(LeftDragTool tool)
    {
        if (tool == leftDragTool) return;
        leftDragTool = tool;
        LeftDragToolChanged?.Invoke(tool);
    }

    /// <summary>For UnityEvents: 0 None, 1 Orbit, 2 Pan, 3 Look.</summary>
    public void SetLeftDragTool(int tool) => SetLeftDragTool((LeftDragTool)tool);

    public void ZoomIn() => ZoomBy(1f / buttonZoomFactor);
    public void ZoomOut() => ZoomBy(buttonZoomFactor);

    /// <summary>Same as pressing <see cref="exitKey"/>.</summary>
    public void RequestExit()
    {
        if (drag != DragMode.None) EndDrag();
        OnExitRequested?.Invoke();
    }

    void ZoomBy(float factor)
    {
        if (orbit == null) return;

        // Not orbit.SetSmoothZoom: its tween sets zoomLevel, whose setter kills that same tween after one step.
        // During a camera move (or a previous click's zoom), continue to its destination with the new zoom, so quick clicks add up.
        bool moving = framing;
        Vector3 pivot = moving ? frameTo : transform.position;
        float distance = (moving ? frameZoomTo : orbit.zoomLevel) * factor;
        if (moving) frameRotationFrom = transform.rotation;
        else framingRotates = false;

        if (pan != null) pan.Stop();
        orbit.Stop();
        StartFraming(pivot, Mathf.Clamp(distance, orbit.zoomLimit.min, orbit.zoomLimit.max), frameDuration);
    }
    #endregion

    #region INPUT
    void HandleInput()
    {
        Mouse mouse = Mouse.current;
        Keyboard keyboard = Keyboard.current;

        if (keyboard != null)
        {
            if (keyboard[exitKey].wasPressedThisFrame)
            {
                RequestExit();
                return;
            }
            if (drag != DragMode.Look && keyboard.fKey.wasPressedThisFrame) Frame(false);
        }

        bool touching = HandleTouch();

        if (mouse != null)
        {
            Vector2 pointer = mouse.position.ReadValue();
            // Touch owns the view while fingers are down and just after (emulated mouse events would start drags).
            if (!touching && Time.unscaledTime >= mouseIgnoredUntil) HandleMouse(mouse, keyboard, pointer);
            lastPointer = pointer; // always, so the next mouse drag doesn't jump
        }

        if (keyboard != null && (drag == DragMode.Look || flyWithoutDrag)) Fly(keyboard);
    }

    float PixelScale => referenceResolution / (float)Mathf.Max(Screen.height, 1);

    void HandleMouse(Mouse mouse, Keyboard keyboard, Vector2 pointer)
    {
        Vector2 delta = (pointer - lastPointer) * PixelScale;

        bool alt = keyboard != null && (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed);

        // Start one drag at a time, like the Scene view. Presses on the toolbar (or other blockers) are left to the UI.
        if (drag == DragMode.None)
        {
            bool anyPressed = mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame;
            if (anyPressed && !IsPointerOverBlocker(pointer))
            {
                if (mouse.leftButton.wasPressedThisFrame)
                {
                    DragMode mode = alt ? DragMode.Orbit : ToDragMode(leftDragTool);
                    if (mode != DragMode.None) BeginDrag(mode, mouse.leftButton);
                }
                else if (mouse.rightButton.wasPressedThisFrame) BeginDrag(alt ? DragMode.Zoom : DragMode.Look, mouse.rightButton);
                else if (mouse.middleButton.wasPressedThisFrame) BeginDrag(DragMode.Pan, mouse.middleButton);
            }
        }
        else if (dragButton == null || !dragButton.isPressed)
        {
            EndDrag();
        }

        if (drag != DragMode.None && delta != Vector2.zero) Drag(delta);

        float scroll = mouse.scroll.ReadValue().y;
        if (scroll != 0f && (drag != DragMode.None || !IsPointerOverBlocker(pointer))) Scroll(Mathf.Sign(scroll));
    }

    /// <summary>
    /// One finger = the left drag tool, two fingers = pan + pinch zoom. Reads the Touchscreen's touch controls directly
    /// (no EnhancedTouch, no allocations). True while a touch owns the input (fingers down), so the mouse is skipped.
    /// </summary>
    bool HandleTouch()
    {
        Touchscreen screen = Touchscreen.current;
        if (screen == null) return false;

        // The first two fingers in progress; more are counted but ignored.
        TouchControl a = null, b = null;
        int count = 0;
        var touches = screen.touches;
        for (int i = 0; i < touches.Count; i++)
        {
            TouchControl t = touches[i];
            if (!t.isInProgress) continue;
            if (count == 0) a = t;
            else if (count == 1) b = t;
            count++;
        }

        if (count == 0)
        {
            if (touchFingers != 0 || touchIgnored)
            {
                EndTouchGesture();
                mouseIgnoredUntil = Time.unscaledTime + mouseIgnoreAfterTouch;
            }
            touchIgnored = false;
            return false;
        }

        if (touchIgnored) return true;

        int fingers = Mathf.Min(count, 2);
        int idA = a.touchId.ReadValue();
        int idB = fingers == 2 ? b.touchId.ReadValue() : -1;
        Vector2 posA = a.position.ReadValue();
        Vector2 posB = fingers == 2 ? b.position.ReadValue() : posA;

        if (fingers != touchFingers || idA != touchIdA || (fingers == 2 && idB != touchIdB))
        {
            // The fingers changed: restart the gesture from the current positions, so the view doesn't jump.
            bool wasTwoFinger = touchFingers == 2;
            bool isNew = touchFingers == 0;
            EndTouchGesture();

            // A touch that starts on the toolbar belongs to the UI; one finger left over from a pinch does nothing.
            if ((isNew && IsPointerOverBlocker(posA)) || (wasTwoFinger && fingers == 1))
            {
                touchIgnored = true;
                return true;
            }
            if (drag != DragMode.None) EndDrag(); // a mouse drag in progress

            touchFingers = fingers;
            touchIdA = idA;
            touchIdB = idB;
            touchLastA = posA;
            touchLastB = posB;

            DragMode mode = fingers == 2 ? DragMode.Pan : ToDragMode(leftDragTool);
            if (mode != DragMode.None) BeginDrag(mode, null);
            return true;
        }

        float scale = PixelScale;
        if (fingers == 1)
        {
            Vector2 delta = (posA - touchLastA) * (scale * touchDragSensitivity);
            if (drag != DragMode.None && delta != Vector2.zero) Drag(delta);
        }
        else
        {
            // Pinch: keep the camera distance proportional to the inverse of the finger spread.
            float lastSpread = (touchLastA - touchLastB).magnitude;
            float spread = (posA - posB).magnitude;
            if (lastSpread > 1f && spread > 1f && spread != lastSpread)
            {
                framing = false;
                orbit.zoomLevel *= Mathf.Pow(lastSpread / spread, pinchSensitivity); // setter clamps to the zoom limits
            }

            // Two-finger drag: the midpoint pans.
            Vector2 delta = ((posA + posB) - (touchLastA + touchLastB)) * (0.5f * scale * touchPanSensitivity);
            if (drag == DragMode.Pan && delta != Vector2.zero) Drag(delta);
        }

        touchLastA = posA;
        touchLastB = posB;
        return true;
    }

    /// <summary>Fingers currently down on <paramref name="screen"/> (0 if null).</summary>
    public static int CountTouches(Touchscreen screen)
    {
        if (screen == null) return 0;
        int count = 0;
        var touches = screen.touches;
        for (int i = 0; i < touches.Count; i++)
            if (touches[i].isInProgress) count++;
        return count;
    }

    void EndTouchGesture()
    {
        if (touchFingers != 0 && drag != DragMode.None) EndDrag();
        touchFingers = 0;
        touchIdA = touchIdB = -1;
    }

    static DragMode ToDragMode(LeftDragTool tool) => tool switch
    {
        LeftDragTool.Orbit => DragMode.Orbit,
        LeftDragTool.Pan => DragMode.Pan,
        LeftDragTool.Look => DragMode.Look,
        _ => DragMode.None,
    };

    /// <summary>Is the pointer over a picked element of one of the <see cref="pointerBlockers"/> (not just their full-screen root)?</summary>
    bool IsPointerOverBlocker(Vector2 screenPosition) => UIPointerUtility.IsOverAny(pointerBlockers, screenPosition);

    void BeginDrag(DragMode mode, ButtonControl button)
    {
        drag = mode;
        dragButton = button;
        framing = false;
        entry.delta = Vector3.zero;

        switch (mode)
        {
            case DragMode.Orbit: orbit.StartRotate(entry); break;
            case DragMode.Pan: pan.StartMove(entry); break;
            default: orbit.Stop(); pan.Stop(); break;
        }
    }

    void Drag(Vector2 delta)
    {
        entry.delta = delta;

        switch (drag)
        {
            case DragMode.Orbit:
                orbit.Rotate(entry);
                break;
            case DragMode.Pan:
                pan.Move(entry);
                break;
            case DragMode.Look:
                Look(delta);
                break;
            case DragMode.Zoom:
                entry.scrollDelta = (delta.x - delta.y) * dragZoomSensitivity;
                orbit.Zoom(entry);
                entry.scrollDelta = 0f;
                break;
        }
    }

    void EndDrag()
    {
        entry.delta = Vector3.zero;

        switch (drag)
        {
            case DragMode.Orbit: orbit.FinishRotate(entry); break;
            case DragMode.Pan: pan.FinishMove(entry); break;
        }
        drag = DragMode.None;
        dragButton = null;
    }

    void Scroll(float direction)
    {
        if (drag == DragMode.Look)
        {
            // Scene view: scrolling while flying changes the fly speed.
            flySpeed = Mathf.Clamp(flySpeed * (direction > 0f ? 1.2f : 1f / 1.2f), flySpeedLimit.min, flySpeedLimit.max);
            return;
        }

        framing = false; // framing drives the zoom too
        entry.scrollDelta = direction * scrollStep;
        orbit.Zoom(entry);
        entry.scrollDelta = 0f;
    }
    #endregion

    #region MOVEMENT
    /// <summary>Turns the camera in place: rotates the pivot, then moves it so the camera keeps its position.</summary>
    void Look(Vector2 delta)
    {
        float distance = orbit.zoomLevel;
        Vector3 cameraPosition = transform.position - transform.forward * distance;

        Vector3 euler = transform.eulerAngles;
        float pitch = euler.x > 180f ? euler.x - 360f : euler.x;
        pitch = Mathf.Clamp(pitch - delta.y * lookSensitivity, orbit.XrotationLimit.min, orbit.XrotationLimit.max);
        float yaw = euler.y + delta.x * lookSensitivity;
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);

        if (IsConstrained)
        {
            // Refuse a turn that would look past the target; otherwise re-seat the pivot on the new centre line.
            if (!TryPlacePivot(cameraPosition, rotation, distance, out Vector3 pivot, out float pivotDistance)) return;
            transform.SetPositionAndRotation(pivot, rotation);
            orbit.zoomLevel = pivotDistance;
            return;
        }

        transform.rotation = rotation;
        transform.position = cameraPosition + transform.forward * distance;
    }

    void Fly(Keyboard keyboard)
    {
        Vector3 move = Vector3.zero;
        if (keyboard.wKey.isPressed) move.z += 1f;
        if (keyboard.sKey.isPressed) move.z -= 1f;
        if (keyboard.dKey.isPressed) move.x += 1f;
        if (keyboard.aKey.isPressed) move.x -= 1f;
        if (keyboard.eKey.isPressed) move.y += 1f;
        if (keyboard.qKey.isPressed) move.y -= 1f;
        if (move == Vector3.zero) return;

        // Moving cancels framing and leftover pan/orbit inertia, so they don't fight the movement.
        framing = false;
        if (drag == DragMode.None) { pan.Stop(); orbit.Stop(); }

        float speed = flySpeed * (keyboard.shiftKey.isPressed ? flyBoost : 1f);
        Vector3 step = transform.rotation * move.normalized * (speed * Time.deltaTime);

        if (IsConstrained)
        {
            // Move the camera, keep its direction, and re-seat the pivot where the new centre line crosses the target.
            // A step that would leave the target off the centre line (or out of zoom range) is refused.
            float distance = orbit.zoomLevel;
            Vector3 cameraPosition = transform.position - transform.forward * distance + step;
            if (!TryPlacePivot(cameraPosition, transform.rotation, distance, out Vector3 pivot, out float pivotDistance)) return;
            transform.position = pivot;
            orbit.zoomLevel = pivotDistance;
            return;
        }

        transform.position += step;
    }

    void UpdateFraming()
    {
        if (!framing) return;

        frameTime += Time.deltaTime / frameLength;
        float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(frameTime));
        transform.position = Vector3.LerpUnclamped(frameFrom, frameTo, t);
        orbit.zoomLevel = Mathf.LerpUnclamped(frameZoomFrom, frameZoomTo, t);
        // Rebuilt from the forward axis: Slerp alone would roll the horizon on the way.
        if (framingRotates) transform.rotation = Quaternion.LookRotation(Quaternion.Slerp(frameRotationFrom, frameRotationTo, t) * Vector3.forward, Vector3.up);
        if (frameTime >= 1f) framing = false;
    }

    #region TARGET CONSTRAINT
    bool IsConstrained => constrainToTarget && focusTarget != null;

    /// <summary>Refreshes the bounds the pivot must stay in (the target may move or rotate) and the zoom-out cap.</summary>
    void UpdateConstraintBounds()
    {
        Bounds bounds = GetFocusBounds();
        if (hasFocusArea) bounds.Encapsulate(focusArea);

        float maxDistance = GetFramingDistance(bounds) * maxDistanceFactor;
        orbit.zoomLimit = new MinMax(orbit.zoomLimit.min, Mathf.Max(orbit.zoomLimit.min, maxDistance));

        Vector3 extents = bounds.extents * (1f + boundsPadding);
        extents = Vector3.Max(extents, new Vector3(minBoundsExtent, minBoundsExtent, minBoundsExtent));
        constraintBounds = new Bounds(bounds.center, extents * 2f);
    }

    /// <summary>
    /// Pan, inertia and framing move the pivot directly: clamp it into the bounds, then place the camera from the
    /// final pivot (same formula as CameraOrbit) so this frame shows the constrained view.
    /// </summary>
    void ApplyTargetConstraint()
    {
        Vector3 position = transform.position;
        if (!constraintBounds.Contains(position))
        {
            transform.position = constraintBounds.ClosestPoint(position);
            if (drag != DragMode.Pan) pan.Stop(); // drop pan inertia pushing against the edge
        }

        if (orbit.zoomLevel > orbit.zoomLimit.max) orbit.zoomLevel = orbit.zoomLimit.max;

        SyncCamera();
    }

    /// <summary>
    /// Finds a pivot on the camera's centre line inside the constraint bounds and within the zoom limits, as close to
    /// <paramref name="preferredDistance"/> as possible. False if that line misses the bounds (the target would leave the view).
    /// </summary>
    bool TryPlacePivot(Vector3 cameraPosition, Quaternion rotation, float preferredDistance, out Vector3 pivot, out float distance)
    {
        Vector3 forward = rotation * Vector3.forward;
        pivot = default;
        distance = 0f;

        if (!IntersectRay(cameraPosition, forward, constraintBounds, out float enter, out float exit)) return false;

        float near = Mathf.Max(Mathf.Max(enter, 0f), orbit.zoomLimit.min);
        float far = Mathf.Min(exit, orbit.zoomLimit.max);
        if (near > far) return false;

        distance = Mathf.Clamp(preferredDistance, near, far);
        pivot = cameraPosition + forward * distance;
        return true;
    }

    /// <summary>Slab test: distances along the ray where it enters and leaves the box. False if it misses or the box is behind.</summary>
    static bool IntersectRay(Vector3 origin, Vector3 direction, Bounds box, out float enter, out float exit)
    {
        enter = float.NegativeInfinity;
        exit = float.PositiveInfinity;
        Vector3 min = box.min, max = box.max;

        for (int axis = 0; axis < 3; axis++)
        {
            float o = origin[axis], d = direction[axis];
            if (Mathf.Abs(d) < 1e-6f)
            {
                if (o < min[axis] || o > max[axis]) return false;
                continue;
            }

            float t1 = (min[axis] - o) / d;
            float t2 = (max[axis] - o) / d;
            if (t1 > t2) (t1, t2) = (t2, t1);

            enter = Mathf.Max(enter, t1);
            exit = Mathf.Min(exit, t2);
            if (enter > exit) return false;
        }
        return exit >= 0f;
    }
    #endregion

    Bounds GetFocusBounds()
    {
        // Cached once per target (GetComponentsInChildren allocates).
        if (focusRenderers == null) focusRenderers = focusTarget.GetComponentsInChildren<Renderer>(true);

        bool any = false;
        Bounds bounds = new Bounds(focusTarget.position, Vector3.zero);
        for (int i = 0; i < focusRenderers.Length; i++)
        {
            if (!TryGetWorldBounds(focusRenderers[i], out Bounds b)) continue;
            if (!any) { bounds = b; any = true; }
            else bounds.Encapsulate(b);
        }
        return bounds;
    }

    /// <summary>
    /// Renderer bounds, or the mesh bounds when the renderer reports none (e.g. switched off while a
    /// HologramReveal keeps the object hidden).
    /// </summary>
    internal static bool TryGetWorldBounds(Renderer renderer, out Bounds bounds)
    {
        bounds = default;
        if (renderer == null) return false;

        bounds = renderer.bounds;
        if (bounds.size != Vector3.zero) return true;

        MeshFilter filter = renderer.GetComponent<MeshFilter>();
        Mesh mesh = filter != null ? filter.sharedMesh : null;
        if (mesh == null) return false;

        Bounds local = mesh.bounds;
        Matrix4x4 m = renderer.transform.localToWorldMatrix;
        Vector3 c = local.center, e = local.extents;
        bounds = new Bounds(m.MultiplyPoint3x4(c), Vector3.zero);
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
            bounds.Encapsulate(m.MultiplyPoint3x4(c + corner));
        }
        return true;
    }
    #endregion

    #region UNITY
    void Reset()
    {
        orbit = GetComponent<CameraOrbit>();
        pan = GetComponent<CameraPan>();
    }

    void Awake()
    {
        // The pose this rig starts every view session from (see ResetView).
        transform.GetLocalPositionAndRotation(out initialLocalPosition, out initialLocalRotation);
        if (orbit != null)
        {
            initialZoom = orbit.zoomLevel;
            initialMinZoom = orbit.zoomLimit.min;
        }
    }

    void OnEnable()
    {
        Mouse mouse = Mouse.current;
        if (mouse != null) lastPointer = mouse.position.ReadValue();
        drag = DragMode.None;
        // Fingers already down (e.g. the tap that opened this view) are ignored until lifted.
        touchFingers = 0;
        touchIdA = touchIdB = -1;
        touchIgnored = CountTouches(Touchscreen.current) > 0;

        ResetView();
    }

    void OnDisable()
    {
        if (drag != DragMode.None) EndDrag();
        framing = false;
    }

    void Update()
    {
        if (orbit == null || pan == null) return;

        bool constrained = IsConstrained;
        if (constrained) UpdateConstraintBounds();

        HandleInput();
        UpdateFraming();

        if (constrained) ApplyTargetConstraint();
    }
    #endregion
}
