using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Screen-space panel with square corners: a thin black border around a white background, with a small gap between the
/// two (Panel.uss). <see cref="Play"/> reveals it in three stages, everything being invisible at first:
/// 1. The border draws itself: a dash grows from the bottom centre to the full bottom edge, the sides rise, then the
///    top closes from both corners.
/// 2. The white background fades in.
/// 3. The content appears one element after the other, in document order:
///    - Text: fades in, moving from left to right.
///    - Button: fades in, moving from bottom to top.
///    - Slider / SliderInt: the track fills up, then the fill bar (if the slider has fill enabled), then the handle fades in.
///    - Divider (a plain element without children): fades in, growing from its center to both ends.
///    - Toggle and anything else: fades in.
///
/// Without a call to Play (e.g. in UI Builder) the panel simply shows its final look. Elements with the class "hidden"
/// are left alone. Inline styles set by the animation are cleared when it ends, so USS is in charge again.
///
/// The border is made of plain elements moved by transforms (no mesh rebuild, texture or extra shader), and the
/// animation only ticks while it plays: cheap on WebGL, no per-frame allocations.
///
/// UXML: <c>&lt;AnimatedPanel name="my-panel"&gt; ...content... &lt;/AnimatedPanel&gt;</c>
/// </summary>
[UxmlElement]
public partial class AnimatedPanel : VisualElement
{
    public const string PanelUssClassName = "animated-panel";
    public const string FillUssClassName = PanelUssClassName + "__fill";
    public const string EdgeUssClassName = PanelUssClassName + "__edge";

    const string HiddenUssClassName = "hidden";

    // Seconds.
    const float BottomDuration = 0.16f;
    const float SidesDuration = 0.2f;
    const float TopDuration = 0.14f;
    const float BorderDuration = BottomDuration + SidesDuration + TopDuration;
    const float FillDuration = 0.25f;
    const float ContentStart = BorderDuration + FillDuration * 0.5f;
    const float Stagger = 0.045f;
    const float ItemDuration = 0.3f;
    const float SliderStageDuration = 0.22f;
    // A long frame (loading, shader warm-up) slows the animation down instead of skipping it.
    const float MaxStep = 1f / 20f;

    // Panel pixels.
    const float MoveDistance = 8f;

    enum ItemKind { Fade, Text, Button, Divider, Slider }

    struct Item
    {
        public VisualElement element;
        public ItemKind kind;
        public float start;
        public bool started, done;
        public float opacity;   // from USS, e.g. lower for a disabled button
        public bool vertical;   // divider, slider
        // Slider only; fill is null unless the slider shows one.
        public VisualElement track, fill, handle, handleBorder;
        public bool inverted;

        public float Duration => kind == ItemKind.Slider ? SliderStageDuration * (fill != null ? 3f : 2f) : ItemDuration;
    }

    readonly VisualElement background, bottom, left, right, topLeft, topRight;
    readonly List<Item> items = new List<Item>();
    IVisualElementScheduledItem ticker;
    float time;

    public bool IsPlaying { get; private set; }

    /// <summary>Optional element outside the panel (e.g. a dialog's dimmer) that fades in while the border is drawn.</summary>
    public VisualElement Backdrop { get; set; }

    public AnimatedPanel()
    {
        AddToClassList(PanelUssClassName);

        // Absolute and added first: behind the content, and no effect on its layout.
        background = AddPart(FillUssClassName, null, 50f, 50f);
        bottom = AddPart(EdgeUssClassName, "bottom", 50f, 100f);
        left = AddPart(EdgeUssClassName, "left", 0f, 100f);
        right = AddPart(EdgeUssClassName, "right", 100f, 100f);
        topLeft = AddPart(EdgeUssClassName, "top-left", 0f, 0f);
        topRight = AddPart(EdgeUssClassName, "top-right", 100f, 0f);
    }

    #region PUBLIC
    /// <summary>Plays the reveal from the start. Call it in the same frame the panel is displayed.</summary>
    public void Play()
    {
        Complete();

        Collect(this);
        for (int i = 0; i < items.Count; i++) items[i].element.style.visibility = Visibility.Hidden;

        time = 0f;
        IsPlaying = true;
        ApplyFrame();

        if (ticker == null) ticker = schedule.Execute(Tick).Every(0);
        else ticker.Resume();
    }

    /// <summary>Ends the reveal, leaving everything visible.</summary>
    public void Complete()
    {
        if (!IsPlaying) return;
        IsPlaying = false;
        ticker?.Pause();

        for (int i = 0; i < items.Count; i++) ClearInline(items[i]);
        items.Clear();

        background.style.opacity = StyleKeyword.Null;
        if (Backdrop != null) Backdrop.style.opacity = StyleKeyword.Null;
        SetScale(bottom, 1f, 1f);
        SetScale(left, 1f, 1f);
        SetScale(right, 1f, 1f);
        SetScale(topLeft, 1f, 1f);
        SetScale(topRight, 1f, 1f);
    }
    #endregion

    #region PRIVATE
    VisualElement AddPart(string ussClassName, string modifier, float originX, float originY)
    {
        var part = new VisualElement { pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform };
        part.AddToClassList(ussClassName);
        if (modifier != null) part.AddToClassList(ussClassName + "--" + modifier);
        part.style.transformOrigin = new TransformOrigin(Length.Percent(originX), Length.Percent(originY));
        hierarchy.Add(part);
        return part;
    }

    void Collect(VisualElement parent)
    {
        for (int i = 0; i < parent.hierarchy.childCount; i++)
        {
            VisualElement child = parent.hierarchy[i];
            if (child.ClassListContains(FillUssClassName) || child.ClassListContains(EdgeUssClassName)) continue;
            if (child.ClassListContains(HiddenUssClassName)) continue;

            if (child is Button) AddItem(child, ItemKind.Button);
            else if (child is TextElement) AddItem(child, ItemKind.Text);
            else if (child is Slider slider) AddSlider(slider, slider.direction, slider.inverted);
            else if (child is SliderInt sliderInt) AddSlider(sliderInt, sliderInt.direction, sliderInt.inverted);
            else if (child is ScrollView scroll)
            {
                Collect(scroll.contentContainer);
                AddItem(scroll.verticalScroller, ItemKind.Fade);
                AddItem(scroll.horizontalScroller, ItemKind.Fade);
            }
            else if (child.GetType() == typeof(VisualElement) && child.hierarchy.childCount == 0) AddItem(child, ItemKind.Divider);
            // Other controls (Toggle, text fields, dropdowns...) appear as one; plain containers are entered.
            else if (child.hierarchy.childCount == 0 || child.ClassListContains(BaseField<bool>.ussClassName)) AddItem(child, ItemKind.Fade);
            else Collect(child);
        }
    }

    void AddItem(VisualElement element, ItemKind kind)
    {
        items.Add(new Item { element = element, kind = kind, start = ContentStart + items.Count * Stagger });
    }

    void AddSlider(VisualElement slider, SliderDirection direction, bool inverted)
    {
        var item = new Item
        {
            element = slider,
            kind = ItemKind.Slider,
            start = ContentStart + items.Count * Stagger,
            track = slider.Q("unity-tracker"),
            handle = slider.Q("unity-dragger"),
            handleBorder = slider.Q("unity-dragger-border"),
            vertical = direction == SliderDirection.Vertical,
            inverted = inverted,
        };
        items.Add(item);
    }

    void Tick()
    {
        if (!IsPlaying) return;
        time += Mathf.Min(Time.unscaledDeltaTime, MaxStep);
        if (ApplyFrame()) Complete();
    }

    /// <summary>Returns true once everything has reached its end.</summary>
    bool ApplyFrame()
    {
        SetScale(bottom, EaseOut(Progress(0f, BottomDuration)), 1f);

        float sides = EaseOut(Progress(BottomDuration, SidesDuration));
        SetScale(left, 1f, sides);
        SetScale(right, 1f, sides);

        float top = EaseOut(Progress(BottomDuration + SidesDuration, TopDuration));
        SetScale(topLeft, top, 1f);
        SetScale(topRight, top, 1f);

        if (Backdrop != null) Backdrop.style.opacity = Progress(0f, BorderDuration);
        background.style.opacity = Progress(BorderDuration, FillDuration);

        bool finished = time >= BorderDuration + FillDuration;
        for (int i = 0; i < items.Count; i++)
        {
            Item item = items[i];
            if (item.done) continue;
            if (time < item.start)
            {
                finished = false;
                continue;
            }

            if (!item.started) Begin(ref item);

            if (time >= item.start + item.Duration)
            {
                ClearInline(item);
                item.done = true;
            }
            else
            {
                Apply(item);
                finished = false;
            }
            items[i] = item;
        }
        return finished;
    }

    static void Begin(ref Item item)
    {
        item.started = true;
        item.opacity = item.element.resolvedStyle.opacity;
        item.element.style.visibility = StyleKeyword.Null;

        if (item.kind == ItemKind.Divider)
        {
            // Layout is known by now: grow along the long side. The default transform origin is the center.
            Rect layout = item.element.layout;
            item.vertical = layout.height > layout.width;
        }
        if (item.kind != ItemKind.Slider) return;
        // Looked up now, not in Play: the slider only creates its fill element once it has been laid out.
        item.fill = item.element.Q("unity-fill");
        SetGrowOrigin(item.track, item.vertical, item.inverted);
        SetGrowOrigin(item.fill, item.vertical, item.inverted);
    }

    void Apply(in Item item)
    {
        if (item.kind == ItemKind.Slider)
        {
            ApplySlider(item);
            return;
        }

        float t = EaseOut(Progress(item.start, ItemDuration));
        item.element.style.opacity = t * item.opacity;

        float offset = (1f - t) * MoveDistance;
        if (item.kind == ItemKind.Text) item.element.style.translate = new Translate(-offset, 0f);
        else if (item.kind == ItemKind.Button) item.element.style.translate = new Translate(0f, offset);
        else if (item.kind == ItemKind.Divider) SetGrow(item.element, t, item.vertical);
    }

    void ApplySlider(in Item item)
    {
        // The slider's own opacity brings in its label along with the track.
        float track = EaseOut(Progress(item.start, SliderStageDuration));
        item.element.style.opacity = track * item.opacity;
        SetGrow(item.track, track, item.vertical);

        float handleStart = item.start + SliderStageDuration;
        if (item.fill != null)
        {
            SetGrow(item.fill, EaseOut(Progress(handleStart, SliderStageDuration)), item.vertical);
            handleStart += SliderStageDuration;
        }

        float handle = Progress(handleStart, SliderStageDuration);
        if (item.handle != null) item.handle.style.opacity = handle;
        if (item.handleBorder != null) item.handleBorder.style.opacity = handle;
    }

    static void ClearInline(in Item item)
    {
        item.element.style.visibility = StyleKeyword.Null;
        item.element.style.opacity = StyleKeyword.Null;
        if (item.kind == ItemKind.Text || item.kind == ItemKind.Button) item.element.style.translate = StyleKeyword.Null;
        if (item.kind == ItemKind.Divider) item.element.style.scale = StyleKeyword.Null;
        if (item.kind != ItemKind.Slider) return;

        ClearGrow(item.track);
        ClearGrow(item.fill);
        if (item.handle != null) item.handle.style.opacity = StyleKeyword.Null;
        if (item.handleBorder != null) item.handleBorder.style.opacity = StyleKeyword.Null;
    }

    // Sliders grow from their low end: left, or bottom when vertical.
    static void SetGrowOrigin(VisualElement element, bool vertical, bool inverted)
    {
        if (element == null) return;
        Length x = Length.Percent(vertical ? 50f : inverted ? 100f : 0f);
        Length y = Length.Percent(!vertical ? 50f : inverted ? 0f : 100f);
        element.style.transformOrigin = new TransformOrigin(x, y);
    }

    static void SetGrow(VisualElement element, float amount, bool vertical)
    {
        if (element != null) SetScale(element, vertical ? 1f : amount, vertical ? amount : 1f);
    }

    static void ClearGrow(VisualElement element)
    {
        if (element == null) return;
        element.style.scale = StyleKeyword.Null;
        element.style.transformOrigin = StyleKeyword.Null;
    }

    static void SetScale(VisualElement element, float x, float y) => element.style.scale = new Scale(new Vector2(x, y));

    float Progress(float start, float duration) => Mathf.Clamp01((time - start) / duration);

    static float EaseOut(float t) => 1f - (1f - t) * (1f - t);
    #endregion
}
