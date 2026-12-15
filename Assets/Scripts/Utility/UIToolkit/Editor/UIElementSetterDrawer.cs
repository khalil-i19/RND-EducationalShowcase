using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Foldout with a summary of the assignment, then Document + the setter fields (<see cref="DrawFields"/>):
/// "Element" dropdown (shared with <see cref="UIElementPropertySelectorDrawer"/>) + "Property" dropdown listing every
/// writable property of the element whose type SetByQuery can convert to + a "Value" field matching that property's type.
/// The value is stored as SetByQuery text, so what the field writes is exactly what the query parser reads back.
/// At runtime the setter runs on the UIElementModifier's own target document; the Document here only feeds the dropdowns.
/// The fields are also drawn over SetByQuery(string) listeners of UnityEvents (<see cref="QueryUnityEventDrawer"/>).
/// </summary>
[CustomPropertyDrawer(typeof(UIElementSetter))]
public class UIElementSetterDrawer : PropertyDrawer
{
    static float Line => EditorGUIUtility.singleLineHeight;
    static float Space => EditorGUIUtility.standardVerticalSpacing;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        if (!property.isExpanded) return Line;
        // foldout, document, then the fields
        return 2 * (Line + Space) + FieldsHeight(property.FindPropertyRelative(nameof(UIElementSetter.elementPath)).stringValue);
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        var documentProp = property.FindPropertyRelative(nameof(UIElementSetter.document));
        UIElementSetter current = Read(property);

        EditorGUI.BeginProperty(position, label, property);
        Rect row = new Rect(position.x, position.y, position.width, Line);

        // Header: foldout + "Path → property = value"
        string summary = string.IsNullOrEmpty(current.propertyPath)
            ? "None"
            : $"{UIElementPropertySelectorDrawer.DisplayPath(current.elementPath)} → {current.propertyPath} = {current.value}";
        property.isExpanded = EditorGUI.Foldout(new Rect(row.x, row.y, EditorGUIUtility.labelWidth, Line), property.isExpanded, label, true);
        using (new EditorGUI.DisabledScope(true))
            EditorGUI.LabelField(new Rect(row.x + EditorGUIUtility.labelWidth + 2f, row.y, row.width - EditorGUIUtility.labelWidth - 2f, Line), summary, EditorStyles.miniLabel);

        if (!property.isExpanded)
        {
            EditorGUI.EndProperty();
            return;
        }

        EditorGUI.indentLevel++;

        // Document
        row.y += Line + Space;
        EditorGUI.PropertyField(row, documentProp);
        var document = documentProp.objectReferenceValue as UIDocument;

        // Element, Property, Value. Dropdowns answer later, so they find the struct again by path.
        row.y += Line + Space;
        var serializedObject = property.serializedObject;
        string path = property.propertyPath;
        Rect fields = new Rect(position.x, row.y, position.width, position.yMax - row.y);
        DrawFields(fields, document, current,
            () => Read(serializedObject.FindProperty(path)),
            setter =>
            {
                SerializedProperty p = serializedObject.FindProperty(path);
                if (p == null) return;
                Write(p, setter);
                serializedObject.ApplyModifiedProperties();
            });

        EditorGUI.indentLevel--;
        EditorGUI.EndProperty();
    }

    static UIElementSetter Read(SerializedProperty property) => new UIElementSetter
    {
        document = property.FindPropertyRelative(nameof(UIElementSetter.document)).objectReferenceValue as UIDocument,
        elementPath = property.FindPropertyRelative(nameof(UIElementSetter.elementPath)).stringValue,
        propertyPath = property.FindPropertyRelative(nameof(UIElementSetter.propertyPath)).stringValue,
        value = property.FindPropertyRelative(nameof(UIElementSetter.value)).stringValue,
        valueTypeName = property.FindPropertyRelative(nameof(UIElementSetter.valueTypeName)).stringValue,
    };

    static void Write(SerializedProperty property, UIElementSetter setter)
    {
        property.FindPropertyRelative(nameof(UIElementSetter.elementPath)).stringValue = setter.elementPath;
        property.FindPropertyRelative(nameof(UIElementSetter.propertyPath)).stringValue = setter.propertyPath;
        property.FindPropertyRelative(nameof(UIElementSetter.value)).stringValue = setter.value;
        property.FindPropertyRelative(nameof(UIElementSetter.valueTypeName)).stringValue = setter.valueTypeName;
    }

    #region FIELDS
    /// <summary>Height of <see cref="DrawFields"/>: Element, Property and Value rows, plus a warning for unaddressable names.</summary>
    public static float FieldsHeight(string elementPath)
    {
        int rows = UIElementSetter.IsQuerySafePath(elementPath) ? 3 : 5;
        return rows * Line + (rows - 1) * Space;
    }

    /// <summary>
    /// Element, Property and Value rows for a setter stored anywhere. <paramref name="current"/> is what to show now;
    /// <paramref name="write"/> stores an edited copy, and dropdowns (which answer after this call) edit a fresh
    /// <paramref name="read"/>. The document only feeds the dropdowns; valueTypeName may be dropped by storages that
    /// can't keep it (the type is then known only while the element resolves).
    /// </summary>
    public static void DrawFields(Rect rect, UIDocument document, UIElementSetter current, Func<UIElementSetter> read, Action<UIElementSetter> write)
    {
        int indent = EditorGUI.indentLevel;
        Rect row = new Rect(rect.x, rect.y, rect.width, Line);

        // Element
        VisualElement selectedElement = UIElementPropertySelectorDrawer.DrawElementField(row, document, current.elementPath, picked =>
        {
            UIElementSetter setter = read();
            setter.elementPath = picked;
            write(setter);
        });
        EditorGUI.indentLevel = indent;

        if (!UIElementSetter.IsQuerySafePath(current.elementPath))
        {
            row.y += Line + Space;
            Rect box = EditorGUI.IndentedRect(new Rect(row.x, row.y, row.width, 2 * Line + Space));
            EditorGUI.HelpBox(box, "SetByQuery splits at '.' and ':', so this element's name can't be addressed. Rename it in the UXML.", MessageType.Warning);
            row.y += Line + Space;
        }

        // Property
        row.y += Line + Space;
        List<PropertyOption> options = selectedElement != null ? PropertyCatalog.Get(selectedElement.GetType()) : null;
        PropertyOption option = options?.FirstOrDefault(o => o.path == current.propertyPath);
        DrawPropertyField(row, options, option, current.propertyPath, picked =>
        {
            UIElementSetter setter = read();
            setter.propertyPath = picked.path;
            setter.valueTypeName = picked.type.AssemblyQualifiedName;
            // Keep the value if it still fits the new property, else start from that type's default.
            if (!UIElementModifier.TryConvertValue(setter.value, picked.type, out _))
                setter.value = DefaultText(picked.type);
            write(setter);
        });
        EditorGUI.indentLevel = indent;

        // Value: the type comes from the element when it resolves, else from what was stored when the property was picked.
        row.y += Line + Space;
        Type valueType = option?.type ?? (string.IsNullOrEmpty(current.valueTypeName) ? null : Type.GetType(current.valueTypeName));
        using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(current.propertyPath)))
        {
            string raw = current.value ?? string.Empty;
            string edited = DrawValueField(row, raw, valueType);
            if (edited != raw)
            {
                current.value = edited;
                write(current);
            }
        }
        EditorGUI.indentLevel = indent;
    }

    static void DrawPropertyField(Rect row, List<PropertyOption> options, PropertyOption current, string propertyPath, Action<PropertyOption> onPicked)
    {
        Rect buttonRect = EditorGUI.PrefixLabel(row, new GUIContent("Property", "Writable properties of the element (text, value, ...) and style properties, limited to types SetByQuery can convert."));
        EditorGUI.indentLevel = 0;

        using (new EditorGUI.DisabledScope(options == null))
        {
            bool missing = options != null && !string.IsNullOrEmpty(propertyPath) && current == null;
            string text = string.IsNullOrEmpty(propertyPath) ? "None" : propertyPath;
            if (current != null) text += $"  ({TypeName(current.type)})";
            else if (missing) text += "  (not on this element)";
            var content = new GUIContent(text, missing ? EditorGUIUtility.IconContent("console.warnicon.sml").image : null);

            if (EditorGUI.DropdownButton(buttonRect, content, FocusType.Keyboard) && options != null)
                new PropertyDropdown(new AdvancedDropdownState(), options, onPicked).Show(buttonRect);
        }
    }
    #endregion

    #region VALUE FIELD
    /// <summary>Style keywords offered next to the value of a Style* property.</summary>
    enum StyleMode { Value, Initial, Unset }

    /// <summary>Value row for the given property type. Returns the (possibly edited) value text.</summary>
    static string DrawValueField(Rect row, string raw, Type type)
    {
        Type inner = UIElementModifier.GetStyleValueType(type);

        StyleMode mode = StyleMode.Value;
        if (inner != null && !UIElementModifier.TryConvertValue(raw, inner, out _))
        {
            string keyword = raw.Trim().ToLowerInvariant();
            if (keyword == "initial") mode = StyleMode.Initial;
            else if (keyword == "null") mode = StyleMode.Unset;
        }

        bool convertible = type == null || mode != StyleMode.Value || UIElementModifier.TryConvertValue(raw, type, out _);
        var label = convertible
            ? new GUIContent("Value", type != null ? $"Written as {TypeName(type)}." : "Raw SetByQuery value text (the property's type is unknown until the element resolves).")
            : new GUIContent("Value", EditorGUIUtility.IconContent("console.warnicon.sml").image, $"\"{raw}\" can't be converted to {TypeName(type)}.");

        Rect field = EditorGUI.PrefixLabel(row, label);
        EditorGUI.indentLevel = 0;

        EditorGUI.BeginChangeCheck();
        string result = raw;

        if (type == null)
        {
            result = EditorGUI.TextField(field, raw);
        }
        else if (inner != null)
        {
            const float modeWidth = 64f;
            Rect modeRect = new Rect(field.xMax - modeWidth, field.y, modeWidth, Line);
            field.width -= modeWidth + 2f;

            var newMode = (StyleMode)EditorGUI.EnumPopup(modeRect, GUIContent.none, mode);
            if (newMode != mode)
            {
                result = newMode switch
                {
                    StyleMode.Initial => "initial",
                    StyleMode.Unset => "null",
                    _ => DefaultText(inner),
                };
            }
            else if (mode == StyleMode.Value)
            {
                result = DrawTypedField(field, raw, inner);
            }
            else
            {
                using (new EditorGUI.DisabledScope(true))
                    EditorGUI.LabelField(field, mode == StyleMode.Initial ? "USS initial value" : "No inline value (USS applies)", EditorStyles.miniLabel);
            }
        }
        else
        {
            result = DrawTypedField(field, raw, type);
        }

        return EditorGUI.EndChangeCheck() ? result : raw;
    }

    enum LengthMode { Pixel, Percent, Auto }

    /// <summary>Field for a plain (non-Style*) value type. Returns the new value text.</summary>
    static string DrawTypedField(Rect rect, string raw, Type type)
    {
        bool ok = UIElementModifier.TryConvertValue(raw, type, out object parsed);

        if (type == typeof(string))
            return EditorGUI.TextField(rect, raw);

        if (type == typeof(float))
            return Format(EditorGUI.FloatField(rect, ok ? (float)parsed : 0f));

        if (type == typeof(double))
            return EditorGUI.DoubleField(rect, ok ? (double)parsed : 0d).ToString("R", Inv);

        if (type == typeof(int))
            return EditorGUI.IntField(rect, ok ? (int)parsed : 0).ToString(Inv);

        if (type == typeof(bool))
            return EditorGUI.Toggle(rect, ok && (bool)parsed) ? "true" : "false";

        if (type.IsEnum)
        {
            Enum value = ok ? (Enum)parsed : DefaultEnum(type);
            Enum picked = type.GetCustomAttribute<FlagsAttribute>() != null
                ? EditorGUI.EnumFlagsField(rect, value)
                : EditorGUI.EnumPopup(rect, value);
            return picked.ToString();
        }

        if (type == typeof(Color))
            return "#" + ColorUtility.ToHtmlStringRGBA(EditorGUI.ColorField(rect, ok ? (Color)parsed : Color.white));

        if (type == typeof(Length))
        {
            Length length = ok ? (Length)parsed : new Length(0f);
            LengthMode mode = length.IsAuto() ? LengthMode.Auto : length.unit == LengthUnit.Percent ? LengthMode.Percent : LengthMode.Pixel;

            const float unitWidth = 64f;
            Rect unitRect = new Rect(rect.xMax - unitWidth, rect.y, unitWidth, Line);
            rect.width -= unitWidth + 2f;

            float number = length.IsAuto() ? 0f : length.value;
            using (new EditorGUI.DisabledScope(mode == LengthMode.Auto))
                number = EditorGUI.FloatField(rect, number);
            mode = (LengthMode)EditorGUI.EnumPopup(unitRect, GUIContent.none, mode);

            return mode switch
            {
                LengthMode.Auto => "auto",
                LengthMode.Percent => Format(number) + "%",
                _ => Format(number) + "px",
            };
        }

        return EditorGUI.TextField(rect, raw);
    }

    static string Format(float value) => value.ToString("R", Inv);

    static Enum DefaultEnum(Type type)
    {
        Array values = Enum.GetValues(type);
        return values.Length > 0 ? (Enum)values.GetValue(0) : (Enum)Enum.ToObject(type, 0);
    }

    /// <summary>Value text a freshly picked property starts with.</summary>
    static string DefaultText(Type type)
    {
        Type inner = UIElementModifier.GetStyleValueType(type);
        if (inner != null) return DefaultText(inner);

        if (type == typeof(string)) return string.Empty;
        if (type == typeof(bool)) return "false";
        if (type.IsEnum) return DefaultEnum(type).ToString();
        if (type == typeof(Color)) return "#FFFFFFFF";
        if (type == typeof(Length)) return "0px";
        return "0";
    }

    /// <summary>"StyleEnum&lt;DisplayStyle&gt;" instead of "StyleEnum`1".</summary>
    static string TypeName(Type type)
    {
        if (type == null) return "?";
        if (!type.IsGenericType) return type.Name;
        string name = type.Name;
        int tick = name.IndexOf('`');
        if (tick >= 0) name = name.Substring(0, tick);
        return $"{name}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>";
    }
    #endregion

    #region PROPERTIES
    class PropertyOption
    {
        public string path;
        public Type type;
        public string group;
    }

    /// <summary>Writable members of an element type that SetByQuery can convert to: its own properties, then every IStyle property.</summary>
    static class PropertyCatalog
    {
        static readonly Dictionary<Type, List<PropertyOption>> cache = new Dictionary<Type, List<PropertyOption>>();
        static List<PropertyOption> styleOptions;

        public static List<PropertyOption> Get(Type elementType)
        {
            if (cache.TryGetValue(elementType, out var list)) return list;

            list = new List<PropertyOption>();
            foreach (var entry in UIElementPropertySelectorDrawer.GetWritableElementProperties(elementType))
            {
                if (!UIElementModifier.CanConvert(entry.type)) continue;
                list.Add(new PropertyOption { path = entry.name, type = entry.type, group = elementType.Name });
            }
            list.AddRange(GetStyleOptions());
            cache[elementType] = list;
            return list;
        }

        static List<PropertyOption> GetStyleOptions()
        {
            if (styleOptions != null) return styleOptions;

            styleOptions = new List<PropertyOption>();
            foreach (PropertyInfo info in typeof(IStyle).GetProperties().OrderBy(p => p.Name))
            {
                if (!info.CanWrite || !UIElementModifier.CanConvert(info.PropertyType)) continue;
                styleOptions.Add(new PropertyOption
                {
                    path = UIElementPropertySelector.StylePrefix + info.Name,
                    type = info.PropertyType,
                    group = "Style",
                });
            }
            return styleOptions;
        }
    }

    class PropertyItem : AdvancedDropdownItem
    {
        public readonly PropertyOption option;
        public PropertyItem(PropertyOption option) : base($"{option.path}  ({TypeName(option.type)})") { this.option = option; }
    }

    class PropertyDropdown : AdvancedDropdown
    {
        readonly List<PropertyOption> options;
        readonly Action<PropertyOption> onPicked;

        public PropertyDropdown(AdvancedDropdownState state, List<PropertyOption> options, Action<PropertyOption> onPicked) : base(state)
        {
            this.options = options;
            this.onPicked = onPicked;
            minimumSize = new Vector2(300f, 360f);
        }

        protected override AdvancedDropdownItem BuildRoot()
        {
            var menu = new AdvancedDropdownItem("Properties");
            foreach (var group in options.GroupBy(o => o.group))
            {
                var groupItem = new AdvancedDropdownItem(group.Key);
                foreach (var option in group) groupItem.AddChild(new PropertyItem(option));
                menu.AddChild(groupItem);
            }
            return menu;
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item is PropertyItem property) onPicked(property.option);
        }
    }
    #endregion
}
