using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

/// <summary>
/// A callback argument of any type Unity can serialize, set in the inspector: lets a linker call methods (or set
/// fields/properties) whose parameter isn't one of LinkerChain's built-in param slots, without per-type code.
/// Stored with [SerializeReference] as a <see cref="LinkerParam{T}"/>, so its value is drawn by Unity's own field or
/// the type's PropertyDrawer.
/// </summary>
[Serializable]
public abstract class LinkerParam
{
    public abstract Type ValueType { get; }

    /// <summary>
    /// A call passing the current value to <paramref name="member"/> on <paramref name="target"/>: a method taking
    /// one <see cref="ValueType"/> parameter, a settable property, or a field. Null if the member doesn't fit.
    /// The value is read on each call, so edits made in play mode apply.
    /// </summary>
    public abstract Action Bind(UnityEngine.Object target, MemberInfo member);

    /// <summary>Creates the holder for <paramref name="type"/> (editor side; the result is serialized).</summary>
    public static LinkerParam Create(Type type) => (LinkerParam)Activator.CreateInstance(typeof(LinkerParam<>).MakeGenericType(type));

    #region SUPPORTED TYPES
    // Unity math/data types that serialize without [Serializable].
    static readonly HashSet<Type> unityBuiltins = new HashSet<Type>
    {
        typeof(Vector2), typeof(Vector3), typeof(Vector4), typeof(Vector2Int), typeof(Vector3Int),
        typeof(Quaternion), typeof(Rect), typeof(RectInt), typeof(Bounds), typeof(BoundsInt),
        typeof(Color), typeof(Color32), typeof(LayerMask), typeof(AnimationCurve), typeof(Gradient),
        typeof(Matrix4x4), typeof(Hash128), typeof(RectOffset),
    };

    /// <summary>
    /// Can a value of this type be stored in a <see cref="LinkerParam{T}"/> and edited in the inspector?
    /// Primitives, string, enums, Unity math types, UnityEngine.Object references, [Serializable] structs/classes
    /// (outside System), and one-dimensional arrays / List&lt;T&gt; of those.
    /// </summary>
    public static bool IsSupported(Type type)
    {
        if (type == null) return false;
        if (type.IsArray) return type.GetArrayRank() == 1 && IsSupportedElement(type.GetElementType());
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>)) return IsSupportedElement(type.GetGenericArguments()[0]);
        return IsSupportedElement(type);
    }

    static bool IsSupportedElement(Type type)
    {
        if (type == null || type.IsGenericTypeDefinition || type.IsPointer || type.IsByRef || type.IsArray) return false;
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>)) return false; // Unity can't nest collections
        if (type.IsPrimitive) return type != typeof(IntPtr) && type != typeof(UIntPtr);
        if (type == typeof(string) || type.IsEnum || unityBuiltins.Contains(type)) return true;
        if (typeof(UnityEngine.Object).IsAssignableFrom(type)) return true;
        if (typeof(Delegate).IsAssignableFrom(type)) return false;

        string ns = type.Namespace ?? string.Empty;
        if (ns == "System" || ns.StartsWith("System.", StringComparison.Ordinal)) return false;
        return type.IsDefined(typeof(SerializableAttribute), false) && (type.IsValueType || !type.IsAbstract);
    }
    #endregion
}

[Serializable]
public sealed class LinkerParam<T> : LinkerParam
{
    public T value;

    public override Type ValueType => typeof(T);

    public override Action Bind(UnityEngine.Object target, MemberInfo member)
    {
        switch (member)
        {
            case MethodInfo method:
                var call = (Action<T>)Delegate.CreateDelegate(typeof(Action<T>), target, method, false);
                return call != null ? () => call(value) : null;
            case PropertyInfo property:
                MethodInfo setter = property.GetSetMethod();
                if (setter == null) return null;
                var set = (Action<T>)Delegate.CreateDelegate(typeof(Action<T>), target, setter, false);
                return set != null ? () => set(value) : null;
            case FieldInfo field:
                return () => field.SetValue(target, value);
            default:
                return null;
        }
    }
}
