using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Foldout with a type dropdown for [SerializeReference] TweenModuleBase fields.
/// Lists every concrete [Serializable] TweenModuleBase subclass except those marked [DisabledTweenModule].
/// </summary>
[CustomPropertyDrawer(typeof(TweenModulePickerAttribute))]
public class TweenModulePickerDrawer : PropertyDrawer
{
    static List<Type> moduleTypes;

    static List<Type> ModuleTypes => moduleTypes ??= TypeCache.GetTypesDerivedFrom<TweenModuleBase>()
        .Where(t => !t.IsAbstract && !t.IsGenericType && t.IsDefined(typeof(SerializableAttribute), false))
        .Where(t => !t.IsDefined(typeof(DisabledTweenModuleAttribute), false))
        .OrderBy(t => t.Name)
        .ToList();

    static string DisplayName(Type type) => ObjectNames.NicifyVariableName(type.Name.Replace("TweenModule", string.Empty));

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        float height = EditorGUIUtility.singleLineHeight;
        if (!property.isExpanded || property.propertyType != SerializedPropertyType.ManagedReference || property.managedReferenceValue == null)
            return height;

        foreach (var child in Children(property))
            height += EditorGUIUtility.standardVerticalSpacing + EditorGUI.GetPropertyHeight(child, true);
        return height;
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        if (property.propertyType != SerializedPropertyType.ManagedReference)
        {
            EditorGUI.LabelField(position, label.text, "[TweenModulePicker] needs a [SerializeReference] field");
            return;
        }

        EditorGUI.BeginProperty(position, label, property);

        Rect header = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
        object value = property.managedReferenceValue;

        Rect foldoutRect = new Rect(header.x, header.y, EditorGUIUtility.labelWidth, header.height);
        if (value != null) property.isExpanded = EditorGUI.Foldout(foldoutRect, property.isExpanded, label, true);
        else EditorGUI.LabelField(foldoutRect, label);

        Rect buttonRect = new Rect(header.x + EditorGUIUtility.labelWidth + 2f, header.y, header.width - EditorGUIUtility.labelWidth - 2f, header.height);
        int indent = EditorGUI.indentLevel;
        EditorGUI.indentLevel = 0;
        string current = value == null ? "None" : DisplayName(value.GetType()) + (value.GetType().IsDefined(typeof(DisabledTweenModuleAttribute), false) ? " (disabled)" : string.Empty);
        if (EditorGUI.DropdownButton(buttonRect, new GUIContent(current), FocusType.Keyboard))
            ShowMenu(property, value?.GetType());
        EditorGUI.indentLevel = indent;

        if (value != null && property.isExpanded)
        {
            EditorGUI.indentLevel++;
            float y = header.yMax;
            foreach (var child in Children(property))
            {
                float h = EditorGUI.GetPropertyHeight(child, true);
                y += EditorGUIUtility.standardVerticalSpacing;
                EditorGUI.PropertyField(new Rect(position.x, y, position.width, h), child, true);
                y += h;
            }
            EditorGUI.indentLevel--;
        }

        EditorGUI.EndProperty();
    }

    static IEnumerable<SerializedProperty> Children(SerializedProperty property)
    {
        var it = property.Copy();
        var end = property.GetEndProperty();
        if (!it.NextVisible(true)) yield break;
        while (!SerializedProperty.EqualContents(it, end))
        {
            yield return it.Copy();
            if (!it.NextVisible(false)) yield break;
        }
    }

    static void ShowMenu(SerializedProperty property, Type currentType)
    {
        var serializedObject = property.serializedObject;
        string path = property.propertyPath;
        var menu = new GenericMenu();

        void Assign(Type type)
        {
            var p = serializedObject.FindProperty(path);
            if (p == null) return;
            p.managedReferenceValue = type == null ? null : Activator.CreateInstance(type);
            p.isExpanded = type != null;
            serializedObject.ApplyModifiedProperties();
        }

        menu.AddItem(new GUIContent("None"), currentType == null, () => Assign(null));
        menu.AddSeparator(string.Empty);
        foreach (var type in ModuleTypes)
        {
            var t = type;
            menu.AddItem(new GUIContent(DisplayName(t)), t == currentType, () => Assign(t));
        }
        menu.ShowAsContext();
    }
}
