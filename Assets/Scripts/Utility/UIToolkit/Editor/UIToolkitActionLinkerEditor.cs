using Innoveam;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UIToolkitActionChain = UIToolkitActionLinker.UIToolkitActionChain;
using UIToolkitCallback = UIToolkitActionLinker.UIToolkitCallback;
using UIToolkitEventAttribute = UIToolkitActionLinker.UIToolkitEventAttribute;
using UIToolkitLinkerChain = UIToolkitActionLinker.UIToolkitLinkerChain;

/// <summary>
/// Per link: the element (UIElementPropertySelector, limited to Button/Toggle/Slider), an "Event" dropdown listing
/// the events of the picked element's type, and one or more LinkerCore callback rows (+ / − to add or remove).
/// </summary>
[CustomEditor(typeof(UIToolkitActionLinker), true)]
public class UIToolkitActionLinkerEditor : LinkerCoreEditor
{
    UIToolkitActionLinker current;

    protected override void OnEnable() { base.OnEnable(); current = (UIToolkitActionLinker)target; }

    void OnDisable()
    {
        if (current && Selection.activeGameObject != current.gameObject && current.autoCollapse)
            foreach (var c in current.chain)
                c.shown = false;
    }

    public override void OnInspectorGUI() => DrawChain<UIToolkitActionChain>(current.chain);

    protected override void DrawLink<T>(T link)
    {
        var chain = link as UIToolkitActionChain;
        if (chain == null) return;

        VisualElement element = UIElementPropertySelectorDrawer.ResolveInEditor(chain.element.document, chain.element.elementPath);

        if (Header(current.chain, chain, null, HeaderName(chain), hideCallback: true))
        {
            using (new EditorGUILayout.VerticalScope("helpbox"))
            {
                GUILayout.Space(2);
                DrawElement(chain);
                DrawEventItem(chain, element);
                DrawCallbacks(chain);
                GUILayout.Space(2);
            }
        }
    }

    /// <summary>"Element.Event > FirstCallback (+N)", N being the number of extra callbacks.</summary>
    string HeaderName(UIToolkitActionChain chain)
    {
        FieldInfo field = UIToolkitActionLinker.GetEventField(chain.actionName);
        string action = "None";
        if (field != null)
        {
            string path = string.IsNullOrEmpty(chain.element.elementPath) ? "<root>" : chain.element.elementPath;
            action = $"{path}.{field.GetCustomAttribute<UIToolkitEventAttribute>().displayName.Replace(" ", "")}";
        }

        int extras = 0;
        foreach (UIToolkitCallback extra in chain.extraCallbacks)
            if (extra != null && extra.callbackTarget) extras++;

        return $"{action} > {CallbackName(chain)}{(extras > 0 ? $"  (+{extras})" : "")}";
    }

    /// <summary>Same text LinkerCoreEditor.Header shows for a callback.</summary>
    string CallbackName(LinkerChain link)
    {
        if (!link.callbackTarget) return "None";

        GameObject owner = link.callbackTarget is GameObject go ? go : (link.callbackTarget as Component)?.gameObject;
        string prefix = owner && owner != core.gameObject ? $"({link.callbackTarget.name}) " : "";
        return (prefix + link.callbackTarget.GetType().Name + link.callbackSuffix + "." + link.callbackName).Replace("set_", "");
    }

    #region ELEMENT
    /// <summary>
    /// Drawn through SerializedProperty so the selector's drawer (and its [UIElementFilter]) is used.
    /// The rest of the linker edits the chain objects directly, like the other Innoveam linkers.
    /// </summary>
    void DrawElement(UIToolkitActionChain chain)
    {
        int index = current.chain.IndexOf(chain);
        if (index < 0) return;

        serializedObject.Update();
        SerializedProperty property = serializedObject.FindProperty(
            $"{nameof(UIToolkitActionLinker.chain)}.Array.data[{index}].{nameof(UIToolkitActionChain.element)}");
        if (property == null) return;

        EditorGUILayout.PropertyField(property, new GUIContent("Element"), true);
        serializedObject.ApplyModifiedProperties();
    }
    #endregion

    #region CALLBACKS
    static readonly GUIContent AddCallbackContent = new GUIContent("+", "Add another callback on this event.");
    static readonly GUIContent RemoveCallbackContent = new GUIContent("−", "Remove this callback.");

    static FieldInfo EventFieldOf(LinkerChain link) => UIToolkitActionLinker.GetEventField(link.actionName);

    /// <summary>The chain's own callback, then its extra callbacks, all on the same event.</summary>
    void DrawCallbacks(UIToolkitActionChain chain)
    {
        chain.SyncExtraCallbacks();

        int index = current.chain.IndexOf(chain);
        string chainPath = $"{nameof(UIToolkitActionLinker.chain)}.Array.data[{index}]";

        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUILayout.VerticalScope())
            {
                GetCallbackItem(chain, EventFieldOf);
                DrawCustomParam(chain, chainPath, chain.element.document);
            }

            if (GUILayout.Button(AddCallbackContent, EditorStyles.miniButton, GUILayout.Width(22)))
                AddCallback(chain);
        }

        for (int i = 0; i < chain.extraCallbacks.Count; i++)
        {
            UIToolkitCallback extra = chain.extraCallbacks[i];
            if (extra == null) continue;

            GUILayout.Space(2);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope())
                {
                    GetCallbackItem(extra, EventFieldOf);
                    DrawCustomParam(extra, $"{chainPath}.{nameof(UIToolkitActionChain.extraCallbacks)}.Array.data[{i}]", chain.element.document);
                }

                if (GUILayout.Button(RemoveCallbackContent, EditorStyles.miniButton, GUILayout.Width(22)))
                    RemoveCallback(chain, i);
            }
        }
    }

    #region CUSTOM PARAM
    /// <summary>
    /// LinkerCoreEditor only draws its built-in param types. For any other parameter type the callback's Value is
    /// the chain's <see cref="UIToolkitLinkerChain.param"/> (a LinkerParam&lt;T&gt; matching the parameter), drawn here
    /// with Unity's own field for T or T's PropertyDrawer.
    /// </summary>
    void DrawCustomParam(UIToolkitLinkerChain callback, string callbackPath, UIDocument linkDocument)
    {
        if (!UIToolkitActionLinker.UsesCustomParam(callback))
        {
            if (callback.param != null)
            {
                callback.param = null; // left over from a previous callback
                EditorUtility.SetDirty(core);
            }
            return;
        }
        if (!(callback.valid || callback.overrideParam)) return;

        Type type = ResolveParamType(callback);
        if (type == null) return;

        if (!LinkerParam.IsSupported(type))
        {
            EditorGUILayout.HelpBox($"{type.Name} can't be serialized, so it can't be set in the inspector.", MessageType.Warning);
            return;
        }
        if (callback.paramOverride == LinkerChain.ParamOverride.Reference)
        {
            EditorGUILayout.HelpBox($"Reference only works for built-in param types; set {type.Name} as a Value.", MessageType.Info);
            return;
        }

        bool created = false;
        if (callback.param == null || callback.param.ValueType != type)
        {
            Undo.RegisterCompleteObjectUndo(core, "Callback Param Type");
            callback.param = LinkerParam.Create(type);
            EditorUtility.SetDirty(core);
            created = true;
        }

        serializedObject.Update();
        SerializedProperty property = serializedObject.FindProperty($"{callbackPath}.{nameof(UIToolkitLinkerChain.param)}.value");
        if (property == null) return;
        if (created)
        {
            property.isExpanded = true;
            // A value that points into a UI document (e.g. UIElementSetter) starts on the callback target's document,
            // else on the one this link's element comes from.
            FillEmptyDocuments(property, FindDocument(callback.callbackTarget) ?? linkDocument);
        }

        // Same tinted box LinkerCoreEditor draws its param fields in, so it reads as part of the callback.
        Color color = GUI.color;
        GUI.color = color * 0.6f;
        using (new EditorGUILayout.VerticalScope("helpbox"))
        {
            GUI.color = color;

            // Foldouts draw their arrow left of the label: indent so it stays inside the box.
            int indent = EditorGUI.indentLevel;
            if (property.hasVisibleChildren) EditorGUI.indentLevel++;

            string name = string.IsNullOrEmpty(callback.callbackParamName) ? "Value" : ObjectNames.NicifyVariableName(callback.callbackParamName);
            EditorGUILayout.PropertyField(property, new GUIContent($"{name} ({type.Name})", "Passed to the callback."), true);

            EditorGUI.indentLevel = indent;
        }
        serializedObject.ApplyModifiedProperties();
    }

    const string UIDocumentPPtr = "PPtr<$" + nameof(UIDocument) + ">";

    /// <summary>First UIDocument referenced by the target's serialized fields (e.g. UIElementModifier's target document).</summary>
    static UIDocument FindDocument(UnityEngine.Object target)
    {
        if (!(target is Component component)) return null;

        SerializedProperty it = new SerializedObject(component).GetIterator();
        while (it.NextVisible(true))
            if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue is UIDocument document)
                return document;
        return null;
    }

    /// <summary>Sets every empty UIDocument reference in <paramref name="value"/> (itself included) to <paramref name="document"/>.</summary>
    static void FillEmptyDocuments(SerializedProperty value, UIDocument document)
    {
        if (document == null) return;

        SerializedProperty it = value.Copy();
        SerializedProperty end = value.GetEndProperty();
        do
        {
            if (it.propertyType == SerializedPropertyType.ObjectReference && it.type == UIDocumentPPtr && it.objectReferenceValue == null)
                it.objectReferenceValue = document;
        }
        while (it.Next(true) && !SerializedProperty.EqualContents(it, end));
    }

    /// <summary>The actual parameter type of the picked callback (callbackParamType only stores its short name).</summary>
    static Type ResolveParamType(LinkerChain callback)
    {
        if (!callback.callbackTarget) return null;
        Type targetType = callback.callbackTarget.GetType();

        try
        {
            switch (callback.callbackMemberType)
            {
                case 0:
                    foreach (MethodInfo method in targetType.GetMethods(BindingFlags.Instance | BindingFlags.Public))
                    {
                        if (method.Name != callback.callbackName) continue;
                        ParameterInfo[] parameters = method.GetParameters();
                        if (parameters.Length == 1 && parameters[0].ParameterType.Name == callback.callbackParamType)
                            return parameters[0].ParameterType;
                    }
                    return null;
                case 1: return targetType.GetProperty(callback.callbackName)?.PropertyType;
                case 2: return targetType.GetField(callback.callbackName)?.FieldType;
                default: return null;
            }
        }
        catch (AmbiguousMatchException)
        {
            return null;
        }
    }

    static HashSet<string> customParamNames;

    /// <summary>
    /// Short names of every loaded type <see cref="LinkerParam.IsSupported"/> accepts. LinkerCoreEditor's TypeCheck
    /// only receives a type's name, so this is how it learns which callbacks can be listed. Built once per domain reload.
    /// </summary>
    static HashSet<string> CustomParamNames
    {
        get
        {
            if (customParamNames != null) return customParamNames;

            customParamNames = new HashSet<string>();
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.IsDynamic) continue;

                Type[] types;
                try { types = assembly.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = e.Types; }

                foreach (Type type in types)
                    if (type != null && LinkerParam.IsSupported(type)) customParamNames.Add(type.Name);
            }
            return customParamNames;
        }
    }

    /// <summary>
    /// Also lists callbacks whose parameter is any serializable type (drawn by <see cref="DrawCustomParam"/>).
    /// Only the name is known here; a name shared with an unsupported type is caught when drawing the param.
    /// </summary>
    protected override bool TypeCheck(string tp, string comparer = "")
    {
        if (base.TypeCheck(tp, comparer)) return true;
        if (string.IsNullOrEmpty(tp)) return false;

        if (tp == "List`1") return true; // element type checked when drawn
        if (tp.EndsWith("[]", StringComparison.Ordinal)) tp = tp.Substring(0, tp.Length - 2);
        return UIToolkitActionLinker.BuiltInParamTypes.Contains(tp) || CustomParamNames.Contains(tp);
    }
    #endregion

    void AddCallback(UIToolkitActionChain chain)
    {
        Undo.RegisterCompleteObjectUndo(core, "Add Callback");

        // Starts on the same object as the previous callback: usually the next call goes to the same place.
        LinkerChain previous = chain.extraCallbacks.Count > 0 ? chain.extraCallbacks[chain.extraCallbacks.Count - 1] : chain;
        var extra = new UIToolkitCallback { container = core };
        extra.object2 = previous.object2 ? previous.object2 : core.gameObject;
        extra.object3 = previous.object3 ? previous.object3 : core.gameObject;
        chain.extraCallbacks.Add(extra);
        chain.SyncExtraCallbacks();

        EditorUtility.SetDirty(core);
        GUIUtility.ExitGUI(); // the layout changed: skip the rest of this pass
    }

    void RemoveCallback(UIToolkitActionChain chain, int index)
    {
        Undo.RegisterCompleteObjectUndo(core, "Remove Callback");
        chain.extraCallbacks.RemoveAt(index);
        EditorUtility.SetDirty(core);
        GUIUtility.ExitGUI();
    }
    #endregion

    #region EVENTS
    struct EventOption
    {
        public FieldInfo field;
        public UIToolkitEventAttribute info;
    }

    /// <summary>Events of the element's type; every event when the element can't be resolved in the editor.</summary>
    static List<EventOption> GetEvents(VisualElement element)
    {
        var list = new List<EventOption>();
        foreach (FieldInfo field in UIToolkitActionLinker.EventFields)
        {
            var info = field.GetCustomAttribute<UIToolkitEventAttribute>();
            if (element == null || info.elementType.IsInstanceOfType(element))
                list.Add(new EventOption { field = field, info = info });
        }
        return list;
    }

    static string ParamName(FieldInfo field)
    {
        Type[] args = field.FieldType.GetGenericArguments();
        return args.Length > 0 ? args[0].Name : string.Empty;
    }

    static string Label(EventOption option, bool grouped)
    {
        string param = ParamName(option.field);
        string text = string.IsNullOrEmpty(param) ? option.info.displayName : $"{option.info.displayName} ({param})";
        return grouped ? $"{option.info.elementType.Name}/{text}" : text;
    }

    void DrawEventItem(UIToolkitActionChain chain, VisualElement element)
    {
        FieldInfo selected = UIToolkitActionLinker.GetEventField(chain.actionName);
        UIToolkitEventAttribute selectedInfo = selected?.GetCustomAttribute<UIToolkitEventAttribute>();
        bool mismatch = selectedInfo != null && element != null && !selectedInfo.elementType.IsInstanceOfType(element);

        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label(new GUIContent("Event", "Events offered by the picked element's type."), GUILayout.Width(EditorGUIUtility.labelWidth));

            string text = selected == null
                ? "None"
                : Label(new EventOption { field = selected, info = selectedInfo }, false) + (mismatch ? $"  (not on {element.GetType().Name})" : "");
            var content = new GUIContent(text, mismatch ? EditorGUIUtility.IconContent("console.warnicon.sml").image : null);

            Rect rect = GUILayoutUtility.GetRect(content, EditorStyles.popup, GUILayout.MinWidth(20));
            if (EditorGUI.DropdownButton(rect, content, FocusType.Keyboard, EditorStyles.popup))
            {
                // Without a resolvable element (no UIDocument/UXML yet) every event is listed, grouped by element type.
                List<EventOption> options = GetEvents(element);
                bool grouped = element == null;

                var menu = new GenericMenu();
                menu.AddItem(new GUIContent("None"), selected == null, () => SetEvent(chain, null));
                menu.AddSeparator("");
                foreach (EventOption option in options)
                {
                    FieldInfo field = option.field;
                    menu.AddItem(new GUIContent(Label(option, grouped)), field == selected, () => SetEvent(chain, field));
                }
                menu.DropDown(rect);
            }
        }

        if (mismatch)
            EditorGUILayout.HelpBox($"\"{selectedInfo.displayName}\" is a {selectedInfo.elementType.Name} event; pick an event of {element.GetType().Name}.", MessageType.Warning);

        GUILayout.Space(2);
    }

    void SetEvent(UIToolkitActionChain chain, FieldInfo field)
    {
        Undo.RegisterCompleteObjectUndo(chain.container, "Chain Element Modified");

        if (field == null)
        {
            chain.ClearAction();
        }
        else
        {
            chain.actionTarget = null; // the event lives on the chain itself
            chain.actionSuffix = string.Empty;
            chain.actionMemberType = 2;
            chain.actionName = field.Name;
            chain.actionParamType = ParamName(field);

            // Same rule as ActionLinker: drop a callback whose param can't follow the new event.
            if (chain.actionParamType != chain.callbackParamType && !TypeCheck(chain.callbackParamType))
            {
                chain.ClearCallbacks();
                chain.ClearOverride();
            }
            foreach (UIToolkitCallback extra in chain.extraCallbacks)
            {
                if (extra != null && chain.actionParamType != extra.callbackParamType && !TypeCheck(extra.callbackParamType))
                {
                    extra.ClearCallbacks();
                    extra.ClearOverride();
                }
            }
        }
        chain.SyncExtraCallbacks();

        EditorUtility.SetDirty(chain.container);
    }
    #endregion
}
