using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Unity.Properties;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Document field + "Element" dropdown built from the document's UXML + "Property" dropdown listing the
/// element's float/int properties (its own Unity.Properties members and the numeric style properties).
/// </summary>
[CustomPropertyDrawer(typeof(UIElementPropertySelector))]
public class UIElementPropertySelectorDrawer : PropertyDrawer
{
    static float Line => EditorGUIUtility.singleLineHeight;
    static float Space => EditorGUIUtility.standardVerticalSpacing;

    UIElementFilterAttribute Filter => fieldInfo?.GetCustomAttribute<UIElementFilterAttribute>();

    /// <summary>
    /// The element a path points at in the document's UXML (instantiated off-screen), for editor code that needs
    /// the element's type before play mode. Null when the document has no source asset or the path is missing.
    /// </summary>
    public static VisualElement ResolveInEditor(UIDocument document, string elementPath)
    {
        VisualElement tree = UxmlTreeCache.Get(document != null ? document.visualTreeAsset : null);
        return tree != null ? UIElementModifier.ResolvePath(tree, elementPath) : null;
    }

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        if (Filter is { ElementOnly: true }) return 2 * Line + Space; // document, element (no foldout)
        if (!property.isExpanded) return Line;

        int rows = 4; // foldout, document, element, property
        if ((UIElementPropertyValueType)property.FindPropertyRelative(nameof(UIElementPropertySelector.valueType)).enumValueIndex == UIElementPropertyValueType.Length
            && !string.IsNullOrEmpty(property.FindPropertyRelative(nameof(UIElementPropertySelector.propertyPath)).stringValue))
            rows++;
        return rows * Line + (rows - 1) * Space;
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        var documentProp = property.FindPropertyRelative(nameof(UIElementPropertySelector.document));
        var elementProp = property.FindPropertyRelative(nameof(UIElementPropertySelector.elementPath));
        var propertyProp = property.FindPropertyRelative(nameof(UIElementPropertySelector.propertyPath));
        var typeProp = property.FindPropertyRelative(nameof(UIElementPropertySelector.valueType));
        var unitProp = property.FindPropertyRelative(nameof(UIElementPropertySelector.lengthUnit));
        UIElementFilterAttribute filter = Filter;
        bool elementOnly = filter is { ElementOnly: true };

        EditorGUI.BeginProperty(position, label, property);

        Rect row = new Rect(position.x, position.y, position.width, Line);

        // Element-only selectors are flat rows (Document, Element) that line up with the fields around them,
        // e.g. inside a linker's box; full selectors get a foldout header with a summary of the selection.
        if (!elementOnly)
        {
            string summary = string.IsNullOrEmpty(propertyProp.stringValue)
                ? "None"
                : $"{DisplayPath(elementProp.stringValue)} → {propertyProp.stringValue}";
            property.isExpanded = EditorGUI.Foldout(new Rect(row.x, row.y, EditorGUIUtility.labelWidth, Line), property.isExpanded, label, true);
            using (new EditorGUI.DisabledScope(true))
                EditorGUI.LabelField(new Rect(row.x + EditorGUIUtility.labelWidth + 2f, row.y, row.width - EditorGUIUtility.labelWidth - 2f, Line), summary, EditorStyles.miniLabel);

            if (!property.isExpanded)
            {
                EditorGUI.EndProperty();
                return;
            }

            EditorGUI.indentLevel++;
            row.y += Line + Space;
        }

        // Document
        EditorGUI.PropertyField(row, documentProp);
        var document = documentProp.objectReferenceValue as UIDocument;

        // Element
        row.y += Line + Space;
        VisualElement selectedElement = DrawElementField(row, document, elementProp, filter);
        int indent = EditorGUI.indentLevel;

        if (elementOnly)
        {
            EditorGUI.EndProperty();
            return;
        }

        // Property
        row.y += Line + Space;
        Rect buttonRect = EditorGUI.PrefixLabel(row, new GUIContent("Property", "Float and int properties of the element, including numeric style properties."));
        EditorGUI.indentLevel = 0;
        using (new EditorGUI.DisabledScope(selectedElement == null))
        {
            List<PropertyOption> options = selectedElement != null ? PropertyCatalog.Get(selectedElement.GetType()) : null;
            PropertyOption current = options?.FirstOrDefault(o => o.path == propertyProp.stringValue);
            bool propertyMissing = options != null && !string.IsNullOrEmpty(propertyProp.stringValue) && current == null;

            string text = string.IsNullOrEmpty(propertyProp.stringValue) ? "None" : propertyProp.stringValue;
            if (current != null) text += $"  ({current.typeName})";
            else if (propertyMissing) text += "  (not on this element)";
            var content = new GUIContent(text, propertyMissing ? EditorGUIUtility.IconContent("console.warnicon.sml").image : null);

            if (EditorGUI.DropdownButton(buttonRect, content, FocusType.Keyboard) && options != null)
            {
                var serializedObject = property.serializedObject;
                string pathProp = propertyProp.propertyPath, typePath = typeProp.propertyPath;
                new PropertyDropdown(new AdvancedDropdownState(), options, picked =>
                {
                    var p = serializedObject.FindProperty(pathProp);
                    var t = serializedObject.FindProperty(typePath);
                    if (p == null || t == null) return;
                    p.stringValue = picked.path;
                    t.enumValueIndex = (int)picked.valueType;
                    serializedObject.ApplyModifiedProperties();
                }).Show(buttonRect);
            }
        }
        EditorGUI.indentLevel = indent;

        // Length unit (only for Length style properties)
        if ((UIElementPropertyValueType)typeProp.enumValueIndex == UIElementPropertyValueType.Length && !string.IsNullOrEmpty(propertyProp.stringValue))
        {
            row.y += Line + Space;
            string path = propertyProp.stringValue;
            bool isStyle = path.StartsWith(UIElementPropertySelector.StylePrefix, StringComparison.Ordinal);
            bool percentUnsupported = (LengthUnit)unitProp.enumValueIndex == LengthUnit.Percent
                && (!isStyle || !UIElementPropertySelector.SupportsPercent(path.Substring(UIElementPropertySelector.StylePrefix.Length)));

            var unitLabel = percentUnsupported
                ? new GUIContent("Unit", EditorGUIUtility.IconContent("console.warnicon.sml").image,
                    "This property has no percent reference size: Current/Initial values are read in pixels.")
                : new GUIContent("Unit", "Pixel or percent. Percent uses the same reference size as USS (e.g. parent width for width/margins/padding, parent height for height, parent font size for font size).");
            EditorGUI.PropertyField(row, unitProp, unitLabel);
        }

        EditorGUI.indentLevel--;
        EditorGUI.EndProperty();
    }

    public static string DisplayPath(string path) => string.IsNullOrEmpty(path) ? "<root>" : path;

    /// <summary>
    /// "Element" row: a dropdown of the document's UXML hierarchy writing to <paramref name="elementProp"/> (a path string).
    /// Returns the picked element in the off-screen UXML copy, or null when there is none or it is missing.
    /// Shared with other drawers that point at an element (e.g. <see cref="UIElementSetterDrawer"/>).
    /// </summary>
    public static VisualElement DrawElementField(Rect row, UIDocument document, SerializedProperty elementProp, UIElementFilterAttribute filter = null)
    {
        var serializedObject = elementProp.serializedObject;
        string propertyPath = elementProp.propertyPath;
        return DrawElementField(row, document, elementProp.stringValue, picked =>
        {
            var p = serializedObject.FindProperty(propertyPath);
            if (p == null) return;
            p.stringValue = picked;
            serializedObject.ApplyModifiedProperties();
        }, filter);
    }

    /// <summary>
    /// Same row for a path stored somewhere other than its own SerializedProperty (e.g. inside a query string).
    /// <paramref name="onPicked"/> runs later, from the dropdown, so it must look its storage up again.
    /// </summary>
    public static VisualElement DrawElementField(Rect row, UIDocument document, string elementPath, Action<string> onPicked, UIElementFilterAttribute filter = null)
    {
        string elementTooltip = filter != null && filter.types.Length > 0
            ? $"Elements of the document's UXML. Only {filter.TypeNames} can be picked."
            : "Named elements of the document's UXML.";
        Rect buttonRect = EditorGUI.PrefixLabel(row, new GUIContent("Element", elementTooltip));
        int indent = EditorGUI.indentLevel;
        EditorGUI.indentLevel = 0;

        VisualElement tree = UxmlTreeCache.Get(document != null ? document.visualTreeAsset : null);
        VisualElement selectedElement = tree != null ? UIElementModifier.ResolvePath(tree, elementPath) : null;
        bool elementMissing = tree != null && selectedElement == null;
        bool elementRejected = selectedElement != null && filter != null && !filter.Allows(selectedElement);

        using (new EditorGUI.DisabledScope(tree == null))
        {
            string text = tree == null
                ? (document == null ? "Assign a UIDocument" : "UIDocument has no Source Asset")
                : DisplayPath(elementPath) + (selectedElement == null ? "  (missing)"
                    : elementRejected ? $"  ({selectedElement.GetType().Name}, expected {filter.TypeNames})"
                    : $"  ({selectedElement.GetType().Name})");
            var content = new GUIContent(text, elementMissing || elementRejected ? EditorGUIUtility.IconContent("console.warnicon.sml").image : null);

            if (EditorGUI.DropdownButton(buttonRect, content, FocusType.Keyboard))
            {
                var root = tree;
                Func<VisualElement, bool> allowed = filter != null ? new Func<VisualElement, bool>(filter.Allows) : null;
                new ElementDropdown(new AdvancedDropdownState(), root, allowed, onPicked).Show(buttonRect);
            }
        }
        EditorGUI.indentLevel = indent;
        return selectedElement;
    }

    static readonly Dictionary<Type, List<(string name, Type type)>> writableElementProperties = new Dictionary<Type, List<(string, Type)>>();

    /// <summary>
    /// The writable top-level Unity.Properties members of an element type (what UIElementModifier writes through
    /// at runtime), sorted by name. Found on a throwaway instance; empty if the type can't be instantiated.
    /// </summary>
    public static List<(string name, Type type)> GetWritableElementProperties(Type elementType)
    {
        if (writableElementProperties.TryGetValue(elementType, out var list)) return list;

        list = new List<(string, Type)>();
        writableElementProperties[elementType] = list;

        VisualElement instance;
        try { instance = (VisualElement)Activator.CreateInstance(elementType); }
        catch { return list; }

        var collector = new TopLevelCollector();
        PropertyContainer.TryAccept(collector, ref instance);
        foreach (var entry in collector.found.OrderBy(e => e.name))
            if (!entry.readOnly) list.Add((entry.name, entry.type));
        return list;
    }

    /// <summary>Records the element's own properties without descending into their values.</summary>
    class TopLevelCollector : PropertyVisitor
    {
        public readonly List<(string name, Type type, bool readOnly)> found = new List<(string, Type, bool)>();

        // Not calling base: that would descend into each value's own properties.
        protected override void VisitProperty<TContainer, TValue>(Property<TContainer, TValue> property, ref TContainer container, ref TValue value)
        {
            found.Add((property.Name, typeof(TValue), property.IsReadOnly));
        }
    }

    #region UXML TREE
    /// <summary>
    /// One instantiated (never displayed) copy of each UXML, used to list elements and their types in edit mode.
    /// Cleared whenever UXML/USS assets are reimported.
    /// </summary>
    static class UxmlTreeCache
    {
        static readonly Dictionary<VisualTreeAsset, VisualElement> trees = new Dictionary<VisualTreeAsset, VisualElement>();

        public static VisualElement Get(VisualTreeAsset asset)
        {
            if (asset == null) return null;
            if (!trees.TryGetValue(asset, out var tree) || tree == null)
            {
                // The TemplateContainer plays the role of UIDocument.rootVisualElement: paths are relative to it.
                tree = asset.Instantiate();
                trees[asset] = tree;
            }
            return tree;
        }

        public static void Clear() => trees.Clear();

        class Invalidator : AssetPostprocessor
        {
            static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
            {
                if (imported.Concat(deleted).Concat(moved).Any(p => p.EndsWith(".uxml", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".uss", StringComparison.OrdinalIgnoreCase)))
                    Clear();
            }
        }
    }

    class ElementItem : AdvancedDropdownItem
    {
        public readonly string path;
        public ElementItem(string displayName, string path) : base(displayName) { this.path = path; }
    }

    /// <summary>
    /// Flat, searchable list in hierarchy order (indented by depth). Named elements use their name as path segment,
    /// unnamed ones "Type[i]" (i-th child of that type). Names that resolve to a different element (duplicates) are disabled,
    /// and so are elements the optional filter rejects (kept in the list so the hierarchy stays readable).
    /// </summary>
    class ElementDropdown : AdvancedDropdown
    {
        readonly VisualElement root;
        readonly Func<VisualElement, bool> allowed;
        readonly Action<string> onPicked;

        public ElementDropdown(AdvancedDropdownState state, VisualElement root, Func<VisualElement, bool> allowed, Action<string> onPicked) : base(state)
        {
            this.root = root;
            this.allowed = allowed;
            this.onPicked = onPicked;
            minimumSize = new Vector2(280f, 320f);
        }

        protected override AdvancedDropdownItem BuildRoot()
        {
            var menu = new AdvancedDropdownItem("Elements");
            menu.AddChild(new ElementItem("<root>", string.Empty) { enabled = allowed == null || allowed(root) });
            Add(menu, root, string.Empty, 0);
            return menu;
        }

        void Add(AdvancedDropdownItem menu, VisualElement parent, string parentPath, int depth)
        {
            foreach (VisualElement child in parent.Children())
            {
                bool named = !string.IsNullOrEmpty(child.name);
                string segment = named ? child.name : UIElementModifier.GetIndexSegment(child);
                string path = string.IsNullOrEmpty(parentPath) ? segment : parentPath + "/" + segment;

                string label = new string(' ', depth * 4) + (named ? $"{child.name}  ({child.GetType().Name})" : $"{segment}  (unnamed)");
                var item = new ElementItem(label, path);
                if (UIElementModifier.ResolvePath(root, path) != child)
                {
                    item.name += "  [duplicate name]";
                    item.enabled = false;
                }
                else if (allowed != null && !allowed(child))
                {
                    item.enabled = false;
                }
                menu.AddChild(item);

                Add(menu, child, path, depth + 1);
            }
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item is ElementItem element) onPicked(element.path);
        }
    }
    #endregion

    #region PROPERTIES
    class PropertyOption
    {
        public string path;
        public string typeName;
        public string group;
        public UIElementPropertyValueType valueType;
    }

    /// <summary>
    /// Writable float/int members of an element type: its Unity.Properties bag (what UIElementPropertySelector
    /// writes through at runtime) and every numeric IStyle property.
    /// </summary>
    static class PropertyCatalog
    {
        static readonly Dictionary<Type, List<PropertyOption>> cache = new Dictionary<Type, List<PropertyOption>>();
        static List<PropertyOption> styleOptions;

        public static List<PropertyOption> Get(Type elementType)
        {
            if (cache.TryGetValue(elementType, out var list)) return list;

            list = new List<PropertyOption>();
            list.AddRange(CollectElementProperties(elementType));
            list.AddRange(GetStyleOptions());
            cache[elementType] = list;
            return list;
        }

        static IEnumerable<PropertyOption> CollectElementProperties(Type elementType)
        {
            foreach (var entry in GetWritableElementProperties(elementType))
            {
                if (!UIElementPropertySelector.TryGetValueType(entry.type, out var valueType)) continue;
                yield return new PropertyOption { path = entry.name, typeName = entry.type.Name, group = elementType.Name, valueType = valueType };
            }
        }

        static List<PropertyOption> GetStyleOptions()
        {
            if (styleOptions != null) return styleOptions;

            styleOptions = new List<PropertyOption>();
            foreach (PropertyInfo info in typeof(IStyle).GetProperties().OrderBy(p => p.Name))
            {
                if (!info.CanWrite) continue;
                if (!UIElementPropertySelector.TryGetValueType(info.PropertyType, out var valueType)) continue;
                styleOptions.Add(new PropertyOption
                {
                    path = UIElementPropertySelector.StylePrefix + info.Name,
                    typeName = info.PropertyType.Name,
                    group = "Style",
                    valueType = valueType,
                });
            }
            return styleOptions;
        }
    }

    class PropertyItem : AdvancedDropdownItem
    {
        public readonly PropertyOption option;
        public PropertyItem(PropertyOption option) : base($"{option.path}  ({option.typeName})") { this.option = option; }
    }

    class PropertyDropdown : AdvancedDropdown
    {
        readonly List<PropertyOption> options;
        readonly Action<PropertyOption> onPicked;

        public PropertyDropdown(AdvancedDropdownState state, List<PropertyOption> options, Action<PropertyOption> onPicked) : base(state)
        {
            this.options = options;
            this.onPicked = onPicked;
            minimumSize = new Vector2(280f, 320f);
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
