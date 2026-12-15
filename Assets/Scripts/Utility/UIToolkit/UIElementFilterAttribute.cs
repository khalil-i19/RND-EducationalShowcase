using System;
using UnityEngine.UIElements;

/// <summary>
/// Restricts which elements a <see cref="UIElementPropertySelector"/> field may point at, e.g.
/// [UIElementFilter(typeof(Button), typeof(Toggle))]. Elements of other types stay visible in the
/// inspector dropdown (for context) but can't be picked.
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class UIElementFilterAttribute : Attribute
{
    public readonly Type[] types;

    /// <summary>Only pick the element: hides the Property/Unit rows (for selectors used as element references).</summary>
    public bool ElementOnly { get; set; }

    public UIElementFilterAttribute(params Type[] types)
    {
        this.types = types ?? Array.Empty<Type>();
    }

    /// <summary>True when no types are given or the element derives from one of them.</summary>
    public bool Allows(VisualElement element)
    {
        if (element == null) return false;
        if (types.Length == 0) return true;
        foreach (Type type in types)
            if (type != null && type.IsInstanceOfType(element)) return true;
        return false;
    }

    public string TypeNames => types.Length == 0 ? "any" : string.Join("/", Array.ConvertAll(types, t => t?.Name));
}
