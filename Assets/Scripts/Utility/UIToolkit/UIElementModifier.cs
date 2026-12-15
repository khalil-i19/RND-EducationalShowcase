using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Unity.Properties;
using UnityEngine;
using UnityEngine.Scripting;
using UnityEngine.UIElements;

public class UIElementModifier : MonoBehaviour
{
    [SerializeField] UIDocument targetDocument;

    /// <summary>The document queries run on.</summary>
    public UIDocument TargetDocument => targetDocument;

    VisualElement rootElement;

    #region CACHE
    // Path -> element. Entries are re-resolved when the element is detached (panel == null),
    // and the whole cache is dropped when the document's root changes.
    readonly Dictionary<string, VisualElement> elementCache = new Dictionary<string, VisualElement>();

    // Query string -> parsed query + typed setter. Queries usually come from serialized UnityEvents,
    // so the same strings repeat and only the first call pays for parsing, reflection and conversion.
    readonly Dictionary<string, PropertyQuery> propertyQueryCache = new Dictionary<string, PropertyQuery>();
    readonly Dictionary<string, StyleQuery> styleQueryCache = new Dictionary<string, StyleQuery>();

    class PropertyQuery
    {
        public string path;
        public string propertyName;
        public string rawValue;

        // Built for a specific element type; rebuilt if the path resolves to a different type.
        public Type compiledFor;
        public IValueSetter setter;
    }

    class StyleQuery
    {
        public string path;
        public readonly List<ClassOperation> operations = new List<ClassOperation>();
    }

    struct ClassOperation
    {
        public char op;
        public string[] classNames;
    }

    interface IValueSetter
    {
        bool Apply(VisualElement target);
    }

    // IL2CPP notes: setters are never built with MakeGenericType/Activator or Delegate.CreateDelegate.
    // Unity.Properties' generated property bags call VisitPath<TContainer, TValue> with the real TValue,
    // so the generic code already exists ahead of time; the cached value is stored boxed and unboxed
    // there (no allocation). Reflected UI Toolkit members are kept alive by Assets/link.xml.

    /// <summary>
    /// Sets a Unity.Properties path ("text", "value", "style.opacity", ...) to an already-converted value.
    /// One instance per cached query; Apply is not re-entrant, which is fine on the main thread.
    /// </summary>
    sealed class PropertyPathSetter : PathVisitor, IValueSetter
    {
        readonly PropertyPath path;
        readonly object value;

        public PropertyPathSetter(PropertyPath path, object value)
        {
            this.path = path;
            this.value = value;
        }

        public bool Apply(VisualElement target)
        {
            Reset();
            Path = path;
            return PropertyContainer.TryAccept(this, ref target, out VisitReturnCode returnCode)
                && returnCode == VisitReturnCode.Ok
                && ReturnCode == VisitReturnCode.Ok;
        }

        protected override void VisitPath<TContainer, TValue>(Property<TContainer, TValue> property, ref TContainer container, ref TValue current)
        {
            if (property.IsReadOnly)
            {
                ReturnCode = VisitReturnCode.AccessViolation;
                return;
            }
            if (value is TValue typed)
            {
                property.SetValue(ref container, typed);
                return;
            }
            ReturnCode = VisitReturnCode.InvalidCast;
        }
    }

    /// <summary>
    /// Fallback for IStyle properties that have no Unity.Properties path. Plain reflection with a boxed
    /// value works under IL2CPP as long as the setter isn't stripped (see Assets/link.xml).
    /// </summary>
    sealed class StyleReflectionSetter : IValueSetter
    {
        readonly PropertyInfo property;
        readonly object value;

        public StyleReflectionSetter(PropertyInfo property, object value)
        {
            this.property = property;
            this.value = value;
        }

        public bool Apply(VisualElement target)
        {
            property.SetValue(target.style, value);
            return true;
        }
    }

    /// <summary>
    /// Drops every cached element and query. Lookups also refresh themselves when an element is
    /// detached or the document root changes, so this is only needed after moving or renaming
    /// elements in a tree that stays attached.
    /// </summary>
    [Preserve] // Called from UnityEvents by name.
    public void ClearCache()
    {
        elementCache.Clear();
        propertyQueryCache.Clear();
        styleQueryCache.Clear();
    }
    #endregion

    #region PUBLIC
    /// <summary>
    /// Accepts a query formatted as follows: "{path}.{property}:{value}".
    /// path: The path to the target element in the UI hierarchy, using slash as separator.
    ///       Empty path targets the document root (e.g. ".style.opacity:0").
    /// property: The property of the target element to modify (e.g: "text", "value", "style.opacity").
    ///           A bare style name (e.g. "opacity") falls back to "style.{name}" when the element has no such property.
    /// value: The new value, converted to the property's type (float, int, bool, string, enum, Color, Style*, Length).
    ///        Style properties also accept keywords: auto, none, initial, null.
    /// </summary>
    [Preserve] // Called from UnityEvents by name.
    public void SetByQuery(string query)
    {
        try
        {
            if (!TryGetRoot()) return;

            if (!propertyQueryCache.TryGetValue(query ?? string.Empty, out PropertyQuery entry))
            {
                if (!TryParseQuery(query, out string path, out string propertyName, out string value))
                {
                    Debug.LogError($"[{GetType()}] Malformed query: \"{query}\". Expected \"{{path}}.{{property}}:{{value}}\".", this);
                    return;
                }

                entry = new PropertyQuery { path = path, propertyName = propertyName, rawValue = value };
                propertyQueryCache[query] = entry;
            }

            VisualElement target = GetElement(entry.path);
            if (target == null)
            {
                Debug.LogError($"[{GetType()}] Failed to find element at path \"{entry.path}\" (query: {query})", this);
                return;
            }

            Type targetType = target.GetType();
            if (entry.setter == null || entry.compiledFor != targetType)
            {
                if (!TryCreateSetter(target, entry.propertyName, entry.rawValue, out IValueSetter setter, out string error))
                {
                    Debug.LogError($"[{GetType()}] Failed to set \"{entry.propertyName}\" on {targetType.Name} \"{target.name}\": {error} (query: {query})", this);
                    return;
                }
                entry.setter = setter;
                entry.compiledFor = targetType;
            }

            if (!entry.setter.Apply(target))
            {
                Debug.LogError($"[{GetType()}] Failed to set \"{entry.propertyName}\" on {targetType.Name} \"{target.name}\": property is read-only or rejected the value (query: {query})", this);
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[{GetType()}] Failed to set value by query: {query}.\nError: {e}", this);
        }
    }

    /// <summary>
    /// Same as <see cref="SetByQuery(string)"/>, with the element, property and value picked in the inspector
    /// instead of typed as text: runs the query the setter stands for, on this modifier's target document.
    /// </summary>
    [Preserve] // Called from linkers by name.
    public void SetByQuery(UIElementSetter setter)
    {
        if (setter.document != null && setter.document != targetDocument)
        {
            Debug.LogError($"[{GetType()}] \"{setter}\" was picked from {setter.document.name}, but this modifier targets {(targetDocument != null ? targetDocument.name : "no document")}.", this);
            return;
        }
        SetByQuery(setter.ToString());
    }

    /// <summary>
    /// Applies USS classes that are already defined in the UXML's style sheets, without touching inline styles.
    /// Query format: "{path}:{operations}".
    /// path: Same as SetByQuery (slash separated, empty = document root).
    /// operations: Whitespace-separated USS class selectors, each with an optional prefix:
    ///   ".highlight" or "+.highlight"  add the class
    ///   "-.highlight"                  remove the class
    ///   "~.highlight"                  toggle the class
    ///   ".a.b"                         applies the same operation to both classes
    /// Example: "HUD/StartButton: +.selected -.disabled"
    /// Pseudo-classes (:hover, :active, ...) are driven by input and can't be forced. To reuse a
    /// :hover rule, also give it a class in the USS (".btn:hover, .btn.hover { ... }") and add "hover".
    /// </summary>
    [Preserve] // Called from UnityEvents by name.
    public void SetStyle(string query)
    {
        try
        {
            if (!TryGetRoot()) return;

            if (!styleQueryCache.TryGetValue(query ?? string.Empty, out StyleQuery entry))
            {
                if (!TryParseStyleQuery(query, out entry)) return;
            }

            VisualElement target = GetElement(entry.path);
            if (target == null)
            {
                Debug.LogError($"[{GetType()}] Failed to find element at path \"{entry.path}\" (query: {query})", this);
                return;
            }

            foreach (var operation in entry.operations)
            {
                foreach (string className in operation.classNames)
                {
                    switch (operation.op)
                    {
                        case '+': target.AddToClassList(className); break;
                        case '-': target.RemoveFromClassList(className); break;
                        case '~': target.ToggleInClassList(className); break;
                    }
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[{GetType()}] Failed to set style by query: {query}.\nError: {e}", this);
        }
    }
    #endregion

    #region ELEMENT LOOKUP
    VisualElement GetElement(string path)
    {
        path ??= string.Empty;

        if (elementCache.TryGetValue(path, out VisualElement cached) && cached.panel != null)
            return cached;

        VisualElement element = ResolvePath(rootElement, path);
        if (element != null) elementCache[path] = element;
        else elementCache.Remove(path);

        return element;
    }

    /// <summary>
    /// Resolves a slash-separated element path ("HUD/Panel", "#HUD/#Panel") under root.
    /// Each segment is either:
    ///   "name" / "#name"  first descendant with that name (any depth)
    ///   "Type[i]"         the i-th direct child whose type name is Type, for unnamed elements (e.g. "Label[0]")
    /// Empty path returns root itself. Returns null if any segment isn't found.
    /// </summary>
    public static VisualElement ResolvePath(VisualElement root, string path)
    {
        VisualElement current = root;
        if (current == null || string.IsNullOrEmpty(path)) return current;

        foreach (string segment in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (TryParseIndexSegment(segment, out string typeName, out int index))
            {
                current = GetChildOfType(current, typeName, index);
            }
            else
            {
                string name = segment.StartsWith("#") ? segment.Substring(1) : segment;
                current = current.Q<VisualElement>(name);
            }
            if (current == null) return null;
        }
        return current;
    }

    /// <summary>Path segment for an unnamed element: its type name and position among same-type siblings.</summary>
    public static string GetIndexSegment(VisualElement element)
    {
        string typeName = element.GetType().Name;
        int index = 0;
        if (element.parent != null)
        {
            foreach (VisualElement sibling in element.parent.Children())
            {
                if (sibling == element) break;
                if (sibling.GetType().Name == typeName) index++;
            }
        }
        return $"{typeName}[{index}]";
    }

    static bool TryParseIndexSegment(string segment, out string typeName, out int index)
    {
        typeName = null;
        index = -1;

        int open = segment.IndexOf('[');
        if (open <= 0 || segment[segment.Length - 1] != ']') return false;
        if (!int.TryParse(segment.Substring(open + 1, segment.Length - open - 2), NumberStyles.None, CultureInfo.InvariantCulture, out index)) return false;

        typeName = segment.Substring(0, open);
        return true;
    }

    static VisualElement GetChildOfType(VisualElement parent, string typeName, int index)
    {
        foreach (VisualElement child in parent.Children())
        {
            if (child.GetType().Name != typeName) continue;
            if (index-- == 0) return child;
        }
        return null;
    }
    #endregion

    #region QUERY PARSING
    /// <summary>
    /// Splits "{path}.{property}:{value}". The path ends at the first '.' after the last '/',
    /// and the value starts after the first ':', so dots in property paths ("style.opacity")
    /// and in values ("0.5") are preserved.
    /// </summary>
    static bool TryParseQuery(string query, out string path, out string property, out string value)
    {
        path = property = value = null;
        if (string.IsNullOrWhiteSpace(query)) return false;

        int colon = query.IndexOf(':');
        if (colon < 0) return false;

        string left = query.Substring(0, colon).Trim();
        value = query.Substring(colon + 1).Trim();

        int lastSlash = left.LastIndexOf('/');
        int dot = left.IndexOf('.', lastSlash + 1);
        if (dot < 0) return false;

        path = left.Substring(0, dot);
        property = left.Substring(dot + 1);
        return property.Length > 0;
    }

    /// <summary>
    /// Parses "{path}:{operations}". Valid operations are kept even if some tokens are invalid;
    /// the query is only cached when every token parsed, so errors keep being reported.
    /// </summary>
    bool TryParseStyleQuery(string query, out StyleQuery entry)
    {
        entry = null;

        int colon = query?.IndexOf(':') ?? -1;
        if (colon < 0)
        {
            Debug.LogError($"[{GetType()}] Malformed style query: \"{query}\". Expected \"{{path}}:{{.class ...}}\".", this);
            return false;
        }

        entry = new StyleQuery { path = query.Substring(0, colon).Trim() };
        bool allValid = true;

        foreach (string token in query.Substring(colon + 1).Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (TryParseClassOperation(token, out ClassOperation operation, out string error))
            {
                entry.operations.Add(operation);
            }
            else
            {
                allValid = false;
                Debug.LogError($"[{GetType()}] Invalid class operation \"{token}\": {error} (query: {query})", this);
            }
        }

        if (allValid) styleQueryCache[query] = entry;
        return true;
    }

    static bool TryParseClassOperation(string token, out ClassOperation operation, out string error)
    {
        operation = default;
        error = null;

        char op = '+';
        if (token[0] == '+' || token[0] == '-' || token[0] == '~')
        {
            op = token[0];
            token = token.Substring(1);
        }

        if (token.Contains(":"))
        {
            error = "pseudo-classes can't be forced; give the rule a class instead (e.g. \".btn:hover, .btn.hover\")";
            return false;
        }
        if (!token.StartsWith("."))
        {
            error = "expected a class selector starting with '.'";
            return false;
        }

        string[] classNames = token.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (classNames.Length == 0)
        {
            error = "missing class name";
            return false;
        }

        operation = new ClassOperation { op = op, classNames = classNames };
        return true;
    }
    #endregion

    #region SETTER CREATION
    static bool TryCreateSetter(VisualElement target, string propertyName, string rawValue, out IValueSetter setter, out string error)
    {
        setter = null;
        error = null;

        // Explicit style path: "style.opacity"
        if (propertyName.StartsWith("style."))
            return TryCreateStyleSetter(target, propertyName.Substring("style.".Length), rawValue, out setter, out error);

        // Regular element property (text, value, label, ...), via Unity.Properties.
        if (TryCreatePathSetter(target, new PropertyPath(propertyName), rawValue, out setter, out error))
            return true;
        if (error != null) return false;

        // Fallback: bare style name ("opacity" -> style.opacity).
        if (typeof(IStyle).GetProperty(propertyName) != null)
            return TryCreateStyleSetter(target, propertyName, rawValue, out setter, out error);

        error = "no such property";
        return false;
    }

    /// <summary>
    /// Returns false with error == null when the path doesn't exist, so the caller can try a fallback.
    /// </summary>
    static bool TryCreatePathSetter(VisualElement target, PropertyPath path, string rawValue, out IValueSetter setter, out string error)
    {
        setter = null;
        error = null;

        if (!PropertyContainer.TryGetProperty(target, path, out IProperty property))
            return false;

        Type type = property.DeclaredValueType();
        if (!TryConvert(rawValue, type, out object converted))
        {
            error = $"cannot convert \"{rawValue}\" to {type.Name}";
            return false;
        }

        setter = new PropertyPathSetter(path, converted);
        return true;
    }

    static bool TryCreateStyleSetter(VisualElement target, string styleName, string rawValue, out IValueSetter setter, out string error)
    {
        // Preferred: the style's generated property bag (UI Toolkit exposes "style.*" for data binding).
        if (TryCreatePathSetter(target, new PropertyPath("style." + styleName), rawValue, out setter, out error))
            return true;
        if (error != null) return false;

        PropertyInfo info = typeof(IStyle).GetProperty(styleName);
        if (info == null || !info.CanWrite)
        {
            error = $"IStyle has no settable property \"{styleName}\"";
            return false;
        }

        if (!TryConvert(rawValue, info.PropertyType, out object converted))
        {
            error = $"cannot convert \"{rawValue}\" to {info.PropertyType.Name}";
            return false;
        }

        setter = new StyleReflectionSetter(info, converted);
        return true;
    }
    #endregion

    #region CONVERSION
    /// <summary>
    /// Can a query value be converted to this type? Mirrors <see cref="TryConvert"/>: string, float, double, int,
    /// bool, enums, Color, Length, and Style* wrappers of those (StyleFloat, StyleLength, StyleColor, StyleEnum&lt;T&gt;, ...).
    /// </summary>
    public static bool CanConvert(Type type)
    {
        if (type == null) return false;
        if (type == typeof(string) || type == typeof(float) || type == typeof(double) || type == typeof(int)
            || type == typeof(bool) || type.IsEnum || type == typeof(Color) || type == typeof(Length))
            return true;

        Type inner = GetStyleInnerType(type);
        return inner != null && CanConvert(inner);
    }

    /// <summary>Converts query value text to <paramref name="type"/>, exactly as SetByQuery does.</summary>
    public static bool TryConvertValue(string raw, Type type, out object result) => TryConvert(raw ?? string.Empty, type, out result);

    /// <summary>The value type wrapped by a Style* struct (float for StyleFloat), or null for anything else.</summary>
    public static Type GetStyleValueType(Type type) => type != null ? GetStyleInnerType(type) : null;

    static bool TryConvert(string raw, Type type, out object result)
    {
        result = null;
        raw = raw.Trim();
        var inv = CultureInfo.InvariantCulture;

        if (type == typeof(string)) { result = raw.Trim('"', '\''); return true; }

        if (type == typeof(float))
        {
            if (!float.TryParse(raw, NumberStyles.Float, inv, out float f)) return false;
            result = f; return true;
        }
        if (type == typeof(double))
        {
            if (!double.TryParse(raw, NumberStyles.Float, inv, out double d)) return false;
            result = d; return true;
        }
        if (type == typeof(int))
        {
            if (!int.TryParse(raw, NumberStyles.Integer, inv, out int i)) return false;
            result = i; return true;
        }
        if (type == typeof(bool))
        {
            if (!bool.TryParse(raw, out bool b)) return false;
            result = b; return true;
        }
        if (type.IsEnum)
        {
            // USS keywords are kebab-case: "flex-start" -> FlexStart, "upper-left" -> UpperLeft.
            try { result = Enum.Parse(type, raw.Replace("-", ""), true); return true; }
            catch (ArgumentException) { return false; }
        }
        if (type == typeof(Color))
        {
            if (!TryParseColor(raw, out Color c)) return false;
            result = c; return true;
        }
        if (type == typeof(Length))
        {
            if (!TryParseLength(raw, out Length l)) return false;
            result = l; return true;
        }

        // Style wrappers: StyleFloat, StyleInt, StyleLength, StyleColor, StyleEnum<T>, ...
        // The inner value is tried first so enum keywords like "display: none" win over StyleKeyword.None.
        Type inner = GetStyleInnerType(type);
        if (inner != null)
        {
            if (TryConvert(raw, inner, out object innerValue))
                return TryCreateStyleValue(type, innerValue, out result);

            if (TryParseStyleKeyword(raw, out StyleKeyword keyword))
                return TryCreateStyleValue(type, keyword, out result);

            return false;
        }

        return false;
    }

    /// <summary>
    /// Finds the non-keyword value type of a Style* struct (e.g. float for StyleFloat) through its
    /// IStyleValue&lt;T&gt; interface, which survives code stripping along with the type itself.
    /// Returns null for anything that isn't a style value.
    /// </summary>
    static Type GetStyleInnerType(Type type)
    {
        if (!type.IsValueType) return null;

        foreach (Type i in type.GetInterfaces())
        {
            if (i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IStyleValue<>))
                return i.GetGenericArguments()[0];
        }
        return null;
    }

    /// <summary>
    /// Builds a Style* value from its inner value or a StyleKeyword. The common types are built
    /// directly (no reflection); the rest (StyleEnum&lt;T&gt;, StyleTranslate, ...) use their
    /// constructor via reflection, which Assets/link.xml keeps from being stripped.
    /// </summary>
    static bool TryCreateStyleValue(Type type, object arg, out object result)
    {
        result = null;

        if (arg is StyleKeyword keyword)
        {
            if (type == typeof(StyleFloat)) { result = new StyleFloat(keyword); return true; }
            if (type == typeof(StyleInt)) { result = new StyleInt(keyword); return true; }
            if (type == typeof(StyleLength)) { result = new StyleLength(keyword); return true; }
            if (type == typeof(StyleColor)) { result = new StyleColor(keyword); return true; }
        }
        else
        {
            if (type == typeof(StyleFloat) && arg is float f) { result = new StyleFloat(f); return true; }
            if (type == typeof(StyleInt) && arg is int i) { result = new StyleInt(i); return true; }
            if (type == typeof(StyleLength) && arg is Length l) { result = new StyleLength(l); return true; }
            if (type == typeof(StyleColor) && arg is Color c) { result = new StyleColor(c); return true; }
        }

        try
        {
            result = Activator.CreateInstance(type, arg);
            return true;
        }
        catch (MissingMethodException)
        {
            return false;
        }
    }

    static bool TryParseStyleKeyword(string raw, out StyleKeyword keyword)
    {
        switch (raw.ToLowerInvariant())
        {
            case "auto": keyword = StyleKeyword.Auto; return true;
            case "none": keyword = StyleKeyword.None; return true;
            case "initial": keyword = StyleKeyword.Initial; return true;
            case "null": keyword = StyleKeyword.Null; return true;
            default: keyword = default; return false;
        }
    }

    static bool TryParseLength(string raw, out Length length)
    {
        length = default;
        var inv = CultureInfo.InvariantCulture;
        string s = raw.Trim().ToLowerInvariant();

        if (s == "auto") { length = Length.Auto(); return true; }

        LengthUnit unit = LengthUnit.Pixel;
        if (s.EndsWith("%")) { unit = LengthUnit.Percent; s = s.Substring(0, s.Length - 1); }
        else if (s.EndsWith("px")) { s = s.Substring(0, s.Length - 2); }

        if (!float.TryParse(s, NumberStyles.Float, inv, out float v)) return false;
        length = new Length(v, unit);
        return true;
    }

    /// <summary>Accepts #rgb, #rrggbb, #rrggbbaa, named colors, rgb(r, g, b) and rgba(r, g, b, a) with a in 0-1.</summary>
    static bool TryParseColor(string raw, out Color color)
    {
        color = default;
        string s = raw.Trim().ToLowerInvariant();

        if (s.StartsWith("rgb"))
        {
            int open = s.IndexOf('('), close = s.LastIndexOf(')');
            if (open < 0 || close < open) return false;

            string[] parts = s.Substring(open + 1, close - open - 1).Split(',');
            if (parts.Length != 3 && parts.Length != 4) return false;

            var inv = CultureInfo.InvariantCulture;
            float[] c = new float[4] { 0, 0, 0, 1 };
            for (int i = 0; i < parts.Length; i++)
            {
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, inv, out c[i])) return false;
            }
            color = new Color(c[0] / 255f, c[1] / 255f, c[2] / 255f, c[3]);
            return true;
        }

        return ColorUtility.TryParseHtmlString(s, out color);
    }
    #endregion

    bool TryGetRoot()
    {
        if (targetDocument == null)
        {
            Debug.LogError($"[{GetType()}] No target document assigned.", this);
            return false;
        }

        VisualElement root = targetDocument.rootVisualElement;
        if (root == null)
        {
            Debug.LogError($"[{GetType()}] Root is null. doc={targetDocument}, activeAndEnabled={targetDocument.isActiveAndEnabled}", targetDocument);
            return false;
        }

        // New tree (document re-enabled, visualTreeAsset swapped, live reload): cached elements are stale.
        if (root != rootElement)
        {
            elementCache.Clear();
            rootElement = root;
        }
        return true;
    }
}
