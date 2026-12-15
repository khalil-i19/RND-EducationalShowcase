using System;
using System.Reflection;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Properties;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Kind of numeric value a selected UI Toolkit property holds. Set by the inspector when a property is picked.
/// </summary>
public enum UIElementPropertyValueType
{
    Float,
    Int,
    Length,
}

/// <summary>
/// Points at one numeric (float/int) property of an element inside a UIDocument, e.g. "HUD/Panel" + "style.opacity".
/// The inspector shows the document's UXML hierarchy as a dropdown, then the tweenable properties of the picked element.
/// At runtime it resolves and caches the element, and reads/writes the property as a float.
/// </summary>
[Serializable]
public class UIElementPropertySelector
{
    public const string StylePrefix = "style.";

    public UIDocument document;

    [Tooltip("Slash-separated path resolved by UIElementModifier.ResolvePath: element names, or Type[i] for unnamed elements (e.g. \"Label[0]\"). Empty = document root.")]
    public string elementPath;

    [Tooltip("Unity.Properties path on the element (\"value\") or a style property (\"style.opacity\").")]
    public string propertyPath;

    public UIElementPropertyValueType valueType;

    [Tooltip("Unit written to Length style properties (width, left, font size, ...).")]
    public LengthUnit lengthUnit;

    #region CACHE
    [NonSerialized] VisualElement cachedRoot;
    [NonSerialized] string cachedElementPath;
    [NonSerialized] VisualElement cachedElement;

    [NonSerialized] string cachedPropertyPath;
    [NonSerialized] PropertyPath compiledPath;
    [NonSerialized] PropertyInfo styleSetterFallback;  // IStyle.X, used when the style has no Unity.Properties path
    [NonSerialized] PropertyInfo resolvedStyleGetter;  // IResolvedStyle.X, the computed value of a style property
    [NonSerialized] FloatPathVisitor visitor;
    #endregion

    public bool IsStyleProperty => propertyPath != null && propertyPath.StartsWith(StylePrefix, StringComparison.Ordinal);
    public string StyleName => IsStyleProperty ? propertyPath.Substring(StylePrefix.Length) : null;

    public override string ToString() => $"{(string.IsNullOrEmpty(elementPath) ? "<root>" : elementPath)}.{propertyPath}";

    #region PUBLIC
    /// <summary>
    /// Returns the target element. Looked up again only when the path or document tree changed,
    /// or when the element was detached (document disabled, tree rebuilt).
    /// </summary>
    public VisualElement GetElement()
    {
        if (document == null) return null;

        VisualElement root = document.rootVisualElement;
        bool stale = cachedElement == null
            || cachedElement.panel == null
            || cachedRoot != root
            || cachedElementPath != elementPath;

        if (stale)
        {
            cachedRoot = root;
            cachedElementPath = elementPath;
            cachedElement = UIElementModifier.ResolvePath(root, elementPath);
        }
        return cachedElement;
    }

    /// <summary>
    /// Reads the value the element currently shows. Style properties use the resolved (computed) style,
    /// unless an inline value is set, so values coming from USS are picked up too.
    /// </summary>
    public bool TryGetValue(out float value)
    {
        value = 0f;
        VisualElement element = GetElement();
        if (element == null || string.IsNullOrEmpty(propertyPath)) return false;
        Compile();

        if (IsStyleProperty)
        {
            // Inline value wins (it is what we write while tweening). Lengths are converted to lengthUnit.
            if (visitor.TryGet(element, compiledPath, out value, out bool hasInlineValue) && hasInlineValue)
            {
                if (valueType != UIElementPropertyValueType.Length || visitor.ReadUnit == lengthUnit) return true;
                return TryConvertLength(element, value, visitor.ReadUnit, out value);
            }

            // Computed value (from USS, layout, ...): always in pixels.
            if (resolvedStyleGetter != null && TryToFloat(resolvedStyleGetter.GetValue(element.resolvedStyle), out value))
            {
                if (float.IsNaN(value)) return false; // not laid out yet; callers retry next frame
                if (valueType != UIElementPropertyValueType.Length || lengthUnit == LengthUnit.Pixel) return true;
                return TryConvertLength(element, value, LengthUnit.Pixel, out value);
            }

            return false;
        }

        return visitor.TryGet(element, compiledPath, out value, out _);
    }

    /// <summary>
    /// Can this style property be tweened in percent? Same reference sizes UI Toolkit (Yoga) resolves % against.
    /// </summary>
    public static bool SupportsPercent(string styleName) => GetPercentBasis(styleName) != PercentBasis.None;

    /// <summary>Writes the value, rounded for int properties. Returns false if the element or property can't be found.</summary>
    public bool TrySetValue(float value)
    {
        VisualElement element = GetElement();
        if (element == null || string.IsNullOrEmpty(propertyPath)) return false;
        Compile();

        if (visitor.TrySet(element, compiledPath, value, lengthUnit)) return true;

        if (styleSetterFallback != null)
        {
            object boxed = valueType switch
            {
                UIElementPropertyValueType.Int => new StyleInt(Mathf.RoundToInt(value)),
                UIElementPropertyValueType.Length => new StyleLength(new Length(value, lengthUnit)),
                _ => (object)new StyleFloat(value),
            };
            styleSetterFallback.SetValue(element.style, boxed);
            return true;
        }
        return false;
    }
    #endregion

    #region HELPERS
    void Compile()
    {
        if (visitor != null && cachedPropertyPath == propertyPath) return;

        visitor ??= new FloatPathVisitor();
        cachedPropertyPath = propertyPath;
        compiledPath = new PropertyPath(propertyPath);
        styleSetterFallback = null;
        resolvedStyleGetter = null;

        if (IsStyleProperty)
        {
            string styleName = StyleName;
            PropertyInfo setter = typeof(IStyle).GetProperty(styleName);
            if (setter != null && setter.CanWrite) styleSetterFallback = setter;
            resolvedStyleGetter = typeof(IResolvedStyle).GetProperty(styleName);
        }
    }

    enum PercentBasis
    {
        None,
        ParentWidth,      // width, min/max width, margins, paddings (all edges, like CSS/Yoga)
        ParentHeight,     // height, min/max height
        OffsetWidth,      // left/right: parent's padding box when absolute, content box otherwise
        OffsetHeight,     // top/bottom
        ParentMainAxis,   // flexBasis
        OwnWidth,         // border radii
        ParentFontSize,   // fontSize
    }

    static PercentBasis GetPercentBasis(string styleName)
    {
        switch (styleName)
        {
            case nameof(IStyle.width):
            case nameof(IStyle.minWidth):
            case nameof(IStyle.maxWidth):
            case nameof(IStyle.marginLeft):
            case nameof(IStyle.marginRight):
            case nameof(IStyle.marginTop):
            case nameof(IStyle.marginBottom):
            case nameof(IStyle.paddingLeft):
            case nameof(IStyle.paddingRight):
            case nameof(IStyle.paddingTop):
            case nameof(IStyle.paddingBottom):
                return PercentBasis.ParentWidth;
            case nameof(IStyle.height):
            case nameof(IStyle.minHeight):
            case nameof(IStyle.maxHeight):
                return PercentBasis.ParentHeight;
            case nameof(IStyle.left):
            case nameof(IStyle.right):
                return PercentBasis.OffsetWidth;
            case nameof(IStyle.top):
            case nameof(IStyle.bottom):
                return PercentBasis.OffsetHeight;
            case nameof(IStyle.flexBasis):
                return PercentBasis.ParentMainAxis;
            case nameof(IStyle.borderTopLeftRadius):
            case nameof(IStyle.borderTopRightRadius):
            case nameof(IStyle.borderBottomLeftRadius):
            case nameof(IStyle.borderBottomRightRadius):
                return PercentBasis.OwnWidth;
            case nameof(IStyle.fontSize):
                return PercentBasis.ParentFontSize;
            default:
                return PercentBasis.None;
        }
    }

    /// <summary>Size in pixels that 100% of this style property stands for, or NaN if unknown / not laid out yet.</summary>
    float GetPercentReference(VisualElement element)
    {
        VisualElement parent = element.parent;
        switch (GetPercentBasis(StyleName))
        {
            case PercentBasis.ParentWidth: return parent != null ? parent.contentRect.width : float.NaN;
            case PercentBasis.ParentHeight: return parent != null ? parent.contentRect.height : float.NaN;
            case PercentBasis.OffsetWidth:
                if (parent == null) return float.NaN;
                return element.resolvedStyle.position == Position.Absolute
                    ? parent.layout.width - parent.resolvedStyle.borderLeftWidth - parent.resolvedStyle.borderRightWidth
                    : parent.contentRect.width;
            case PercentBasis.OffsetHeight:
                if (parent == null) return float.NaN;
                return element.resolvedStyle.position == Position.Absolute
                    ? parent.layout.height - parent.resolvedStyle.borderTopWidth - parent.resolvedStyle.borderBottomWidth
                    : parent.contentRect.height;
            case PercentBasis.ParentMainAxis:
                if (parent == null) return float.NaN;
                FlexDirection direction = parent.resolvedStyle.flexDirection;
                return direction == FlexDirection.Row || direction == FlexDirection.RowReverse
                    ? parent.contentRect.width
                    : parent.contentRect.height;
            case PercentBasis.OwnWidth: return element.layout.width;
            case PercentBasis.ParentFontSize: return parent != null ? parent.resolvedStyle.fontSize : float.NaN;
            default: return float.NaN;
        }
    }

    [NonSerialized] bool warnedPercent;

    /// <summary>
    /// Converts a length between px and %. Fails while layout isn't ready (callers retry next frame).
    /// Properties with no known % basis keep their pixel value and log a warning once.
    /// </summary>
    bool TryConvertLength(VisualElement element, float value, LengthUnit fromUnit, out float result)
    {
        result = value;
        if (fromUnit == lengthUnit) return true;

        if (!SupportsPercent(StyleName))
        {
            if (!warnedPercent)
            {
                warnedPercent = true;
                Debug.LogWarning($"[{nameof(UIElementPropertySelector)}] \"{propertyPath}\" has no percent reference size; using its pixel value as is ({this}).", document);
            }
            return true;
        }

        float reference = GetPercentReference(element);
        if (float.IsNaN(reference)) return false;
        if (reference == 0f) { result = 0f; return true; }

        result = fromUnit == LengthUnit.Pixel
            ? value / reference * 100f   // px -> %
            : value * reference / 100f;  // % -> px
        return true;
    }

    static bool TryToFloat(object boxed, out float value)
    {
        switch (boxed)
        {
            case float f: value = f; return true;
            case int i: value = i; return true;
            case double d: value = (float)d; return true;
            case long l: value = l; return true;
            case StyleFloat sf: value = sf.value; return true;
            case StyleInt si: value = si.value; return true;
            case StyleLength sl: value = sl.value.value; return true;
            case Length len: value = len.value; return true;
            default: value = 0f; return false;
        }
    }

    /// <summary>
    /// Is this a value type the tween can drive? Shared with the inspector so both agree on what is listed.
    /// </summary>
    public static bool TryGetValueType(Type type, out UIElementPropertyValueType valueType)
    {
        if (type == typeof(float) || type == typeof(double) || type == typeof(StyleFloat)) { valueType = UIElementPropertyValueType.Float; return true; }
        if (type == typeof(int) || type == typeof(long) || type == typeof(StyleInt)) { valueType = UIElementPropertyValueType.Int; return true; }
        if (type == typeof(StyleLength) || type == typeof(Length)) { valueType = UIElementPropertyValueType.Length; return true; }
        valueType = default;
        return false;
    }
    #endregion

    /// <summary>
    /// Reads/writes a Unity.Properties path as a float without boxing, so it can run every frame.
    /// IL2CPP: the property bags call VisitPath with the real TValue, so the generic code exists ahead of time
    /// (same approach as UIElementModifier). Not re-entrant; main thread only.
    /// </summary>
    sealed class FloatPathVisitor : PathVisitor
    {
        bool writing;
        float io;
        LengthUnit unit;
        bool hasValue;
        bool handled;

        /// <summary>Unit of the last Length/StyleLength read.</summary>
        public LengthUnit ReadUnit { get; private set; }

        public bool TryGet(VisualElement element, PropertyPath path, out float value, out bool hasInlineValue)
        {
            writing = false;
            bool ok = Run(element, path);
            value = io;
            hasInlineValue = hasValue;
            return ok;
        }

        public bool TrySet(VisualElement element, PropertyPath path, float value, LengthUnit lengthUnit)
        {
            writing = true;
            io = value;
            unit = lengthUnit;
            return Run(element, path);
        }

        bool Run(VisualElement element, PropertyPath path)
        {
            Reset();
            Path = path;
            handled = false;
            hasValue = false;
            ReadUnit = LengthUnit.Pixel;
            return PropertyContainer.TryAccept(this, ref element, out VisitReturnCode code)
                && code == VisitReturnCode.Ok
                && ReturnCode == VisitReturnCode.Ok
                && handled;
        }

        protected override void VisitPath<TContainer, TValue>(Property<TContainer, TValue> property, ref TContainer container, ref TValue current)
        {
            if (writing && property.IsReadOnly)
            {
                ReturnCode = VisitReturnCode.AccessViolation;
                return;
            }

            handled = true;
            Type t = typeof(TValue);

            if (t == typeof(float))
            {
                if (writing) { float v = io; property.SetValue(ref container, UnsafeUtility.As<float, TValue>(ref v)); }
                else { io = UnsafeUtility.As<TValue, float>(ref current); hasValue = true; }
            }
            else if (t == typeof(double))
            {
                if (writing) { double v = io; property.SetValue(ref container, UnsafeUtility.As<double, TValue>(ref v)); }
                else { io = (float)UnsafeUtility.As<TValue, double>(ref current); hasValue = true; }
            }
            else if (t == typeof(int))
            {
                if (writing) { int v = Mathf.RoundToInt(io); property.SetValue(ref container, UnsafeUtility.As<int, TValue>(ref v)); }
                else { io = UnsafeUtility.As<TValue, int>(ref current); hasValue = true; }
            }
            else if (t == typeof(long))
            {
                if (writing) { long v = Mathf.RoundToInt(io); property.SetValue(ref container, UnsafeUtility.As<long, TValue>(ref v)); }
                else { io = UnsafeUtility.As<TValue, long>(ref current); hasValue = true; }
            }
            else if (t == typeof(StyleFloat))
            {
                ref StyleFloat s = ref UnsafeUtility.As<TValue, StyleFloat>(ref current);
                if (writing) { var v = new StyleFloat(io); property.SetValue(ref container, UnsafeUtility.As<StyleFloat, TValue>(ref v)); }
                else { io = s.value; hasValue = s.keyword == StyleKeyword.Undefined; }
            }
            else if (t == typeof(StyleInt))
            {
                ref StyleInt s = ref UnsafeUtility.As<TValue, StyleInt>(ref current);
                if (writing) { var v = new StyleInt(Mathf.RoundToInt(io)); property.SetValue(ref container, UnsafeUtility.As<StyleInt, TValue>(ref v)); }
                else { io = s.value; hasValue = s.keyword == StyleKeyword.Undefined; }
            }
            else if (t == typeof(StyleLength))
            {
                ref StyleLength s = ref UnsafeUtility.As<TValue, StyleLength>(ref current);
                if (writing) { var v = new StyleLength(new Length(io, unit)); property.SetValue(ref container, UnsafeUtility.As<StyleLength, TValue>(ref v)); }
                // auto/none/initial are keywords, not values: the caller falls back to the resolved style.
                else { io = s.value.value; ReadUnit = s.value.unit; hasValue = s.keyword == StyleKeyword.Undefined && !s.value.IsAuto() && !s.value.IsNone(); }
            }
            else if (t == typeof(Length))
            {
                ref Length l = ref UnsafeUtility.As<TValue, Length>(ref current);
                if (writing) { var v = new Length(io, unit); property.SetValue(ref container, UnsafeUtility.As<Length, TValue>(ref v)); }
                else { io = l.value; ReadUnit = l.unit; hasValue = !l.IsAuto() && !l.IsNone(); }
            }
            else
            {
                handled = false;
                ReturnCode = VisitReturnCode.InvalidCast;
            }
        }
    }
}
