using System;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// One "set this property of that element to this value" assignment, picked in the inspector: an element of a
/// UIDocument, any writable property of it (its own properties or style properties), and the value to write.
/// It is the serializable form of a <see cref="UIElementModifier.SetByQuery(string)"/> query: <see cref="ToString"/>
/// returns "{elementPath}.{propertyPath}:{value}", and SetByQuery(UIElementSetter) runs exactly that query.
/// Plain data with no cache: element lookup and value conversion are cached by the UIElementModifier, per query text.
/// </summary>
[Serializable]
public struct UIElementSetter : IEquatable<UIElementSetter>
{
    [Tooltip("Document whose UXML the inspector lists. At runtime the query runs on the UIElementModifier's target document, which should be this one.")]
    public UIDocument document;

    [Tooltip("Slash-separated path resolved by UIElementModifier.ResolvePath: element names, or Type[i] for unnamed elements (e.g. \"Label[0]\"). Empty = document root.")]
    public string elementPath;

    [Tooltip("Unity.Properties path on the element (\"text\", \"value\") or a style property (\"style.display\").")]
    public string propertyPath;

    [Tooltip("Value in SetByQuery text form (e.g. \"0.5\", \"true\", \"#FF0000FF\", \"50%\", \"Flex\", \"initial\").")]
    public string value;

    [Tooltip("Assembly-qualified type of the property. Set by the inspector so it can draw the value field even when the element can't be resolved.")]
    public string valueTypeName;

    /// <summary>The equivalent SetByQuery query: "{elementPath}.{propertyPath}:{value}".</summary>
    public override string ToString() => $"{elementPath}.{propertyPath}:{value}";

    /// <summary>
    /// Splits query text the way SetByQuery does (path ends at the first '.' after the last '/', value starts after
    /// the first ':'), but also accepts incomplete queries ("HUD/Panel", "HUD/Panel.text") so an editor can build one
    /// up piece by piece. The document is left empty.
    /// </summary>
    public static UIElementSetter FromQuery(string query)
    {
        var setter = new UIElementSetter { elementPath = string.Empty, propertyPath = string.Empty, value = string.Empty };
        if (string.IsNullOrEmpty(query)) return setter;

        int colon = query.IndexOf(':');
        string left = (colon < 0 ? query : query.Substring(0, colon)).Trim();
        if (colon >= 0) setter.value = query.Substring(colon + 1).Trim();

        int dot = left.IndexOf('.', left.LastIndexOf('/') + 1);
        setter.elementPath = dot < 0 ? left : left.Substring(0, dot);
        setter.propertyPath = dot < 0 ? string.Empty : left.Substring(dot + 1);
        return setter;
    }

    /// <summary>
    /// SetByQuery splits a query at the first '.' after the last '/' and at the first ':', so element names
    /// containing either character can't be addressed.
    /// </summary>
    public static bool IsQuerySafePath(string elementPath)
    {
        if (string.IsNullOrEmpty(elementPath)) return true;
        return elementPath.IndexOf(':') < 0 && elementPath.IndexOf('.', elementPath.LastIndexOf('/') + 1) < 0;
    }

    public bool Equals(UIElementSetter other) =>
        document == other.document
        && elementPath == other.elementPath
        && propertyPath == other.propertyPath
        && value == other.value;

    public override bool Equals(object obj) => obj is UIElementSetter other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(document, elementPath, propertyPath, value);
}
