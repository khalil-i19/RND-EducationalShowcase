using System;
using UnityEngine;

/// <summary>
/// Hides a TweenModuleBase subclass from the module dropdown. Existing data that already uses it still loads and plays.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class DisabledTweenModuleAttribute : Attribute { }

/// <summary>
/// Draws a [SerializeReference] TweenModuleBase field with a dropdown of the enabled module types.
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class TweenModulePickerAttribute : PropertyAttribute { }
