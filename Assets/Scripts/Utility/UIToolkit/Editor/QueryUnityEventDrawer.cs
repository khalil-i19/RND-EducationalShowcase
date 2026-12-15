using System;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UIElements;

/// <summary>
/// Unity's UnityEvent inspector, plus the <see cref="UIElementSetter"/> picker (Element / Property / Value) under every
/// listener that calls UIElementModifier.SetByQuery(string). The listener still stores a plain query string
/// ("{element}.{property}:{value}") and still shows it in Unity's own text field; the picker reads and rewrites that
/// string. Elements are listed from the modifier's own target document, the one the query runs on.
/// UnityEvent can't pass a UIElementSetter itself: its persistent calls only take void/int/float/string/bool/Object.
/// </summary>
[CustomPropertyDrawer(typeof(UnityEventBase), true)]
public class QueryUnityEventDrawer : UnityEventDrawer
{
    static float Line => EditorGUIUtility.singleLineHeight;
    static float Space => EditorGUIUtility.standardVerticalSpacing;

    // Unity's left column (enabled state + target object) is 30% of the row; the method dropdown starts 5px after it.
    const float LeftColumn = 0.3f;
    const float ColumnGap = 5f;

    /// <summary>
    /// Always the IMGUI version: listener rows are customized through DrawEvent/ReorderableList, which Unity's
    /// UI Toolkit version (a ListView with private item builders) doesn't go through. Looks the same either way.
    /// </summary>
    public override VisualElement CreatePropertyGUI(SerializedProperty property) => null;

    protected override void SetupReorderableList(ReorderableList list)
    {
        base.SetupReorderableList(list);

        float rowHeight = list.elementHeight; // Unity's fixed listener height
        list.elementHeightCallback = index => rowHeight + ExtraHeight(list, index);
        list.drawElementCallback = (rect, index, isActive, isFocused) =>
        {
            base.DrawEvent(new Rect(rect.x, rect.y, rect.width, rowHeight), index, isActive, isFocused);
            DrawQueryFields(list, rect, index);
        };
    }

    static float ExtraHeight(ReorderableList list, int index)
    {
        if (!TryGetQueryListener(list, index, out _, out SerializedProperty argument)) return 0f;
        return UIElementSetterDrawer.FieldsHeight(UIElementSetter.FromQuery(argument.stringValue).elementPath) + Space;
    }

    static void DrawQueryFields(ReorderableList list, Rect rect, int index)
    {
        if (!TryGetQueryListener(list, index, out UIElementModifier modifier, out SerializedProperty argument)) return;

        // Unity draws its two rows from rect.y + 3; the fields go right under them.
        float top = rect.y + 3f + 2f * (Line + Space);
        UIElementSetter setter = UIElementSetter.FromQuery(argument.stringValue);
        Rect fields = new Rect(rect.x, top, rect.width, UIElementSetterDrawer.FieldsHeight(setter.elementPath));

        // Labels under the target column, fields under the method dropdown.
        float labelWidth = EditorGUIUtility.labelWidth;
        int indent = EditorGUI.indentLevel;
        EditorGUIUtility.labelWidth = rect.width * LeftColumn + ColumnGap;
        EditorGUI.indentLevel = 0;

        // Dropdowns answer after this repaint: look the string up again then.
        SerializedObject serializedObject = argument.serializedObject;
        string argumentPath = argument.propertyPath;
        UIElementSetterDrawer.DrawFields(fields, modifier.TargetDocument, setter,
            () => UIElementSetter.FromQuery(serializedObject.FindProperty(argumentPath)?.stringValue),
            edited =>
            {
                SerializedProperty p = serializedObject.FindProperty(argumentPath);
                if (p == null) return;
                p.stringValue = edited.ToString();
                serializedObject.ApplyModifiedProperties();
            });

        EditorGUIUtility.labelWidth = labelWidth;
        EditorGUI.indentLevel = indent;
    }

    /// <summary>Is listener <paramref name="index"/> a UIElementModifier.SetByQuery(string) call?</summary>
    static bool TryGetQueryListener(ReorderableList list, int index, out UIElementModifier modifier, out SerializedProperty argument)
    {
        modifier = null;
        argument = null;

        SerializedProperty listeners = list.serializedProperty;
        if (listeners == null || index < 0 || index >= listeners.arraySize) return false;

        SerializedProperty listener = listeners.GetArrayElementAtIndex(index);
        modifier = listener.FindPropertyRelative("m_Target")?.objectReferenceValue as UIElementModifier;
        if (modifier == null) return false;
        if (listener.FindPropertyRelative("m_MethodName")?.stringValue != nameof(UIElementModifier.SetByQuery)) return false;
        if (listener.FindPropertyRelative("m_Mode")?.intValue != (int)PersistentListenerMode.String) return false;

        argument = listener.FindPropertyRelative("m_Arguments.m_StringArgument");
        return argument != null;
    }
}
