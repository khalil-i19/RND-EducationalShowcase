using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Numbered circular buttons (points of interest) marking the direct sub-parts of the selected
/// <see cref="InteractablePart"/>, each joined by a line to the world-space center of its sub-part. Clicking one
/// selects that sub-part, which then shows its own. Nothing is shown for a part without sub-parts.
///
/// Every marker appears in two stages, one marker shortly after the other:
/// 1. The line grows from the sub-part's center to the marker.
/// 2. The button fades in.
///
/// Placement: each marker is a point in world space at <see cref="distance"/> from its sub-part's center, pointing away
/// from the middle of the selected part, as seen by the camera. The points stay put in the world while the camera moves,
/// and are placed again (gliding over) once it has turned by <see cref="relayoutAngle"/>, so lines don't end up pointing
/// at the camera. Everything is measured from renderer bounds and relative to the size of the selected part: no anchors,
/// and any model at any scale works.
///
/// WebGL: elements are pooled and only moved by transforms (no layout or mesh rebuild), and nothing is allocated per
/// frame. Add this document to the Pointer Blockers of PartInteractionController and SceneViewController, so a press on
/// a marker neither picks what is behind it nor drags the camera. Styles: PartPoi.uss.
/// </summary>
// After CinemachineBrain has placed the camera in its LateUpdate, or the markers would lag a frame behind.
[DefaultExecutionOrder(1000)]
[DisallowMultipleComponent]
[RequireComponent(typeof(UIDocument))]
public class PartPoiOverlay : MonoBehaviour
{
    const string RootUssClassName = "part-poi-root";
    const string LineUssClassName = "part-poi__line";
    // The look of the project's standard outlined button (Dialog.uss), made round by PartPoi.uss.
    const string ButtonUssClassName = "dialog-button";
    const string PoiUssClassName = "part-poi";

    // Panel pixels. The line is laid out once at this size and then only scaled and turned.
    const float LineLength = 100f;
    const float LineThickness = 4f; // half of it is the soft edge, see CreateLineTexture
    // A long frame (loading, shader warm-up) slows the animation down instead of skipping it.
    const float MaxStep = 1f / 20f;
    const int SpreadPasses = 24;

    [SerializeField] UIDocument document;
    [SerializeField] PartInteractionController controller;
    [Tooltip("Camera showing the parts. Empty = Camera.main (looked up once).")]
    [SerializeField] Camera targetCamera;

    [Header("Placement (1 = radius of the selected part)")]
    [Tooltip("Distance from a sub-part's center to its marker.")]
    [SerializeField, Min(0.05f)] float distance = 0.45f;
    [Tooltip("Markers stay within this distance from the middle of the selected part, so they fit in the framed view.")]
    [SerializeField, Min(0.1f)] float maxReach = 0.95f;
    [Tooltip("Smallest gap between two markers. Reduced automatically when there are many.")]
    [SerializeField, Min(0f)] float spacing = 0.32f;
    [Tooltip("Degrees the camera may turn around the part before the markers are placed again.")]
    [SerializeField, Range(5f, 90f)] float relayoutAngle = 30f;
    [Tooltip("How fast markers glide to a new place.")]
    [SerializeField, Min(0.1f)] float relayoutSpeed = 6f;

    [Header("Animation (seconds)")]
    [Tooltip("Wait before the first line, while the camera starts moving to the part.")]
    [SerializeField, Min(0f)] float startDelay = 0.3f;
    [SerializeField, Min(0f)] float stagger = 0.07f;
    [Tooltip("Longest wait between the first and the last marker, however many there are.")]
    [SerializeField, Min(0f)] float maxStagger = 0.8f;
    [SerializeField, Min(0.01f)] float lineDuration = 0.35f;
    [SerializeField, Min(0.01f)] float fadeDuration = 0.25f;

    class Marker
    {
        public VisualElement line;
        public Button button;

        public InteractablePart part;
        // In the part's own space, so the marker follows a part that moves without measuring it again every frame.
        public Vector3 localCenter;
        // World-space, from the sub-part's center to the marker.
        public Vector3 offset, targetOffset;
        // Layout only: on the plane facing the camera, relative to the middle of the selected part.
        public Vector2 center, place;

        public bool lineShown, buttonShown;
    }

    readonly List<Marker> markers = new List<Marker>(); // pooled; the first activeCount are in use
    int activeCount;

    VisualElement root;
    VisualElement layer;
    Texture2D lineTexture;
    bool bound;

    InteractablePart shown;
    Vector3 shownLocalCenter;
    float shownRadius;
    Vector3 layoutDirection;
    float time;

    #region SHOW
    void Show(InteractablePart part)
    {
        Hide();
        if (part == null || layer == null || !part.TryGetBounds(out Bounds bounds)) return;

        IReadOnlyList<InteractablePart> parts = part.SubParts;
        for (int i = 0; i < parts.Count; i++)
        {
            InteractablePart child = parts[i];
            if (child == null || !child.isActiveAndEnabled || !child.TryGetBounds(out Bounds childBounds)) continue;

            if (activeCount == markers.Count) markers.Add(CreateMarker(activeCount));
            Marker marker = markers[activeCount++];
            marker.part = child;
            marker.localCenter = child.transform.InverseTransformPoint(childBounds.center);
        }
        if (activeCount == 0) return;

        shown = part;
        shownLocalCenter = part.transform.InverseTransformPoint(bounds.center);
        shownRadius = Mathf.Max(bounds.extents.magnitude, 1e-5f);
        layoutDirection = Vector3.zero; // placed on the next LateUpdate
        time = -startDelay;
    }

    void Hide()
    {
        for (int i = 0; i < activeCount; i++)
        {
            SetLineShown(markers[i], false);
            SetButtonShown(markers[i], false);
            markers[i].part = null;
        }
        activeCount = 0;
        shown = null;
    }

    void OnClicked(Marker marker)
    {
        if (marker.part != null && controller != null) controller.Select(marker.part);
    }
    #endregion

    #region PLACEMENT
    /// <summary>Places the markers on the plane through the selected part that faces the camera.</summary>
    void Place(Vector3 center, Vector3 direction, Vector3 cameraUp)
    {
        Vector3 right = Vector3.Cross(cameraUp, direction);
        if (right.sqrMagnitude < 1e-6f) right = Vector3.Cross(Vector3.forward, direction);
        if (right.sqrMagnitude < 1e-6f) right = Vector3.right;
        right.Normalize();
        Vector3 up = Vector3.Cross(direction, right);

        float length = distance * shownRadius;
        float reach = maxReach * shownRadius;
        for (int i = 0; i < activeCount; i++)
        {
            Marker marker = markers[i];
            Vector3 fromCenter = GetCenter(marker) - center;
            marker.center = new Vector2(Vector3.Dot(fromCenter, right), Vector3.Dot(fromCenter, up));

            // In (or straight behind) the middle there is no way out to follow: fan those out instead.
            Vector2 outward = marker.center;
            if (outward.magnitude > shownRadius * 0.05f) outward.Normalize();
            else
            {
                float angle = (90f + i * 137.5f) * Mathf.Deg2Rad;
                outward = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            }
            marker.place = Vector2.ClampMagnitude(marker.center + outward * length, reach);
        }

        Spread(Mathf.Min(spacing, maxReach * 1.2f / Mathf.Sqrt(activeCount)) * shownRadius, reach);

        for (int i = 0; i < activeCount; i++)
        {
            Marker marker = markers[i];
            Vector2 offset = marker.place - marker.center;
            marker.targetOffset = right * offset.x + up * offset.y;
        }
    }

    /// <summary>Pushes markers apart that would overlap, and off each other's lines (e.g. sub-parts in a row).</summary>
    void Spread(float gap, float reach)
    {
        for (int pass = 0; pass < SpreadPasses; pass++)
        {
            bool moved = false;
            for (int i = 0; i < activeCount; i++)
            {
                for (int j = i + 1; j < activeCount; j++)
                {
                    Vector2 between = markers[j].place - markers[i].place;
                    float length = between.magnitude;
                    if (length >= gap) continue;

                    if (length > gap * 0.01f) between /= length;
                    else
                    {
                        // On top of each other: any direction will do, but not the same one for every pair.
                        float angle = (i + j) * 137.5f * Mathf.Deg2Rad;
                        between = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    }
                    Vector2 push = between * ((gap - length) * 0.5f);
                    markers[i].place = Vector2.ClampMagnitude(markers[i].place - push, reach);
                    markers[j].place = Vector2.ClampMagnitude(markers[j].place + push, reach);
                    moved = true;
                }
                for (int j = 0; j < activeCount; j++)
                {
                    if (j != i) moved |= PushOffLine(markers[i], markers[j], gap * 0.6f, reach);
                }
            }
            if (!moved) return;
        }
    }

    static bool PushOffLine(Marker marker, Marker other, float gap, float reach)
    {
        Vector2 line = other.place - other.center;
        float lengthSquared = line.sqrMagnitude;
        if (lengthSquared < 1e-12f) return false;

        float along = Mathf.Clamp01(Vector2.Dot(marker.place - other.center, line) / lengthSquared);
        Vector2 away = marker.place - (other.center + line * along);
        float length = away.magnitude;
        if (length >= gap) return false;

        // Exactly on the line: step off sideways.
        if (length > gap * 0.01f) away /= length;
        else away = Vector2.Perpendicular(line).normalized;
        marker.place = Vector2.ClampMagnitude(marker.place + away * ((gap - length) * 0.5f), reach);
        return true;
    }

    static Vector3 GetCenter(Marker marker) => marker.part.transform.TransformPoint(marker.localCenter);
    #endregion

    #region DRAW
    void UpdateMarkers(Camera cam)
    {
        Transform camTransform = cam.transform;
        Vector3 center = shown.transform.TransformPoint(shownLocalCenter);
        Vector3 direction = (center - camTransform.position).normalized;

        bool first = layoutDirection == Vector3.zero;
        if (first || Vector3.Angle(direction, layoutDirection) > relayoutAngle)
        {
            layoutDirection = direction;
            Place(center, direction, camTransform.up);
        }

        float step = Mathf.Min(Time.unscaledDeltaTime, MaxStep);
        time += step;
        float glide = first ? 1f : 1f - Mathf.Exp(-relayoutSpeed * step);
        float wait = activeCount > 1 ? Mathf.Min(stagger, maxStagger / (activeCount - 1)) : 0f;

        for (int i = 0; i < activeCount; i++)
        {
            Marker marker = markers[i];
            marker.offset = Vector3.Lerp(marker.offset, marker.targetOffset, glide);

            float started = time - i * wait;
            // Parts destroyed or switched off meanwhile lose their marker.
            if (started <= 0f || marker.part == null || !marker.part.isActiveAndEnabled)
            {
                SetLineShown(marker, false);
                SetButtonShown(marker, false);
                continue;
            }
            Draw(marker, cam, started);
        }
    }

    void Draw(Marker marker, Camera cam, float started)
    {
        Vector3 from = GetCenter(marker);
        Vector3 to = from + marker.offset;
        Transform camTransform = cam.transform;
        // Points behind the camera would be mirrored onto the screen.
        bool inFront = Vector3.Dot(from - camTransform.position, camTransform.forward) > cam.nearClipPlane
            && Vector3.Dot(to - camTransform.position, camTransform.forward) > cam.nearClipPlane;

        Vector2 start = Vector2.zero, end = Vector2.zero;
        float length = 0f;
        if (inFront)
        {
            start = RuntimePanelUtils.CameraTransformWorldToPanel(layer.panel, from, cam);
            end = RuntimePanelUtils.CameraTransformWorldToPanel(layer.panel, to, cam);
            // Up to the edge of the circle, so it doesn't show through while the button fades in.
            length = (end - start).magnitude - marker.button.layout.width * 0.5f;
        }

        bool lineShown = inFront && length > 0.5f;
        SetLineShown(marker, lineShown);
        if (lineShown)
        {
            float grown = length * EaseOut(Mathf.Clamp01(started / lineDuration));
            marker.line.style.translate = new Translate(start.x, start.y - LineThickness * 0.5f);
            marker.line.style.rotate = new Rotate(Mathf.Atan2(end.y - start.y, end.x - start.x) * Mathf.Rad2Deg);
            marker.line.style.scale = new Scale(new Vector2(grown / LineLength, 1f));
        }

        float fade = Mathf.Clamp01((started - lineDuration) / fadeDuration);
        bool buttonShown = inFront && fade > 0f;
        SetButtonShown(marker, buttonShown);
        if (buttonShown)
        {
            Rect size = marker.button.layout;
            marker.button.style.translate = new Translate(end.x - size.width * 0.5f, end.y - size.height * 0.5f);
            marker.button.style.opacity = fade;
        }
    }

    // Hidden elements are invisible to the pointer too. Set on changes only.
    static void SetLineShown(Marker marker, bool value)
    {
        if (marker.lineShown == value) return;
        marker.lineShown = value;
        marker.line.style.visibility = value ? Visibility.Visible : Visibility.Hidden;
    }

    static void SetButtonShown(Marker marker, bool value)
    {
        if (marker.buttonShown == value) return;
        marker.buttonShown = value;
        marker.button.style.visibility = value ? Visibility.Visible : Visibility.Hidden;
    }

    static float EaseOut(float t) => 1f - (1f - t) * (1f - t);
    #endregion

    #region ELEMENTS
    Marker CreateMarker(int index)
    {
        var marker = new Marker
        {
            line = new VisualElement { pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform },
            // Pointer-only, like the rest of the UI: WASD would otherwise move focus instead of the camera.
            button = new Button { text = (index + 1).ToString(), focusable = false, usageHints = UsageHints.DynamicTransform },
        };
        marker.line.AddToClassList(LineUssClassName);
        marker.line.style.width = LineLength;
        marker.line.style.height = LineThickness;
        marker.line.style.backgroundImage = lineTexture;
        marker.line.style.transformOrigin = new TransformOrigin(Length.Percent(0f), Length.Percent(50f));
        marker.line.style.visibility = Visibility.Hidden;

        marker.button.AddToClassList(ButtonUssClassName);
        marker.button.AddToClassList(PoiUssClassName);
        marker.button.style.visibility = Visibility.Hidden;
        marker.button.clicked += () => OnClicked(marker);

        // Lines first: no line is drawn over a button.
        layer.Insert(index, marker.line);
        layer.Add(marker.button);
        return marker;
    }

    /// <summary>White strip fading out at its long edges: smooth lines at any angle without MSAA. Tinted by USS.</summary>
    static Texture2D CreateLineTexture()
    {
        var texture = new Texture2D(1, 4, TextureFormat.RGBA32, false)
        {
            name = "Part POI line",
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };
        var clear = new Color32(255, 255, 255, 0);
        var solid = new Color32(255, 255, 255, 255);
        texture.SetPixels32(new[] { clear, solid, solid, clear });
        texture.Apply(false, true);
        return texture;
    }
    #endregion

    #region BIND
    void Bind()
    {
        Unbind();

        if (document == null) document = GetComponent<UIDocument>();
        root = document != null ? document.rootVisualElement : null;
        if (root == null || controller == null) return;

        // The document spans the screen: only the buttons should catch the pointer.
        root.pickingMode = PickingMode.Ignore;
        if (lineTexture == null) lineTexture = CreateLineTexture();
        layer = new VisualElement { name = "part-poi-root", pickingMode = PickingMode.Ignore };
        layer.AddToClassList(RootUssClassName);
        root.Add(layer);

        controller.SelectionChanged += Show;
        bound = true;
        Show(controller.Selected);
    }

    void Unbind()
    {
        if (!bound) return;
        Hide();
        controller.SelectionChanged -= Show;
        layer.RemoveFromHierarchy();
        layer = null;
        markers.Clear();
        bound = false;
    }
    #endregion

    #region UNITY
    void Reset() => document = GetComponent<UIDocument>();

    // UIDocument (re)builds its tree in its own OnEnable: bind from Start, and on later re-enables.
    void OnEnable() { if (didStart) Bind(); }
    void Start() => Bind();
    void OnDisable() => Unbind();

    void OnDestroy()
    {
        if (lineTexture != null) Destroy(lineTexture);
    }

    void LateUpdate()
    {
        if (activeCount == 0) return;
        if (shown == null) { Hide(); return; }

        if (targetCamera == null) targetCamera = Camera.main;
        // New elements have no size until the panel has laid them out.
        if (targetCamera == null || layer.panel == null || float.IsNaN(markers[activeCount - 1].button.layout.width)) return;
        UpdateMarkers(targetCamera);
    }
    #endregion
}
