using Innoveam;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Links UI Toolkit element events (Button clicked, Toggle/Slider value changed, ...) to methods, properties or
/// fields of other objects, like ActionLinker does for System.Action fields.
/// Each link picks an element of a UIDocument through <see cref="UIElementPropertySelector"/>, one of the events
/// that element type offers, and a callback. Callback parameters follow the LinkerCore rules: matching params are
/// passed through, otherwise the value is set in the inspector (Value) or read from another member (Reference).
/// Elements are looked up again whenever the document rebuilds its tree (document re-enabled, UXML swapped).
/// </summary>
[AddComponentMenu("Innoveam/Logic/UI Toolkit Action Linker")]
public class UIToolkitActionLinker : LinkerCore, IInitializable
{
    /// <summary>
    /// Marks a chain field as an event of an element type. The field name is what the chain stores as actionName.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class UIToolkitEventAttribute : Attribute
    {
        public readonly Type elementType;
        public readonly string displayName;

        public UIToolkitEventAttribute(Type elementType, string displayName)
        {
            this.elementType = elementType;
            this.displayName = displayName;
        }
    }

    /// <summary>
    /// Param types LinkerChain stores and LinkerCore calls with on its own (its iparam/fparam/... slots).
    /// Any other type goes through <see cref="UIToolkitLinkerChain.param"/>.
    /// </summary>
    public static readonly HashSet<string> BuiltInParamTypes = new HashSet<string>
    {
        "", "Void", "Null", "Int32", "Single", "Boolean", "String", "Color",
        "Vector2", "Vector3", "GameObject", "Transform", "RectTransform", "GameObject[]",
    };

    /// <summary>Does this callback take a param that isn't one of LinkerChain's built-in slots?</summary>
    public static bool UsesCustomParam(LinkerChain callback) => !BuiltInParamTypes.Contains(callback.callbackParamType ?? string.Empty);

    /// <summary>
    /// Base of this linker's chains: adds a value of any serializable type to the params LinkerChain can hold,
    /// used as the Value of callbacks whose parameter isn't a built-in one (e.g. UIElementModifier.SetByQuery(UIElementSetter)).
    /// </summary>
    [Serializable]
    public abstract class UIToolkitLinkerChain : LinkerChain
    {
        [Tooltip("Value passed to a callback whose parameter type LinkerChain has no slot for. Created by the inspector to match the callback.")]
        [SerializeReference]
        public LinkerParam param;
    }

    /// <summary>
    /// An extra callback of a chain's event. Only its callback/override/param fields are used: the event
    /// (actionName, actionParamType) is copied from the owning chain.
    /// </summary>
    [Serializable]
    public class UIToolkitCallback : UIToolkitLinkerChain { }

    [Serializable]
    public class UIToolkitActionChain : UIToolkitLinkerChain
    {
        [UIElementFilter(typeof(Button), typeof(Toggle), typeof(Slider), ElementOnly = true)]
        public UIElementPropertySelector element = new UIElementPropertySelector();

        // The events a chain can pick. To support another element/event: add a field here and a case in Bind().
        [UIToolkitEvent(typeof(Button), "Clicked")]
        public Action ButtonClicked;

        [UIToolkitEvent(typeof(Toggle), "Value Changed")]
        public Action<bool> ToggleValueChanged;
        [UIToolkitEvent(typeof(Toggle), "Turned On")]
        public Action ToggleOn;
        [UIToolkitEvent(typeof(Toggle), "Turned Off")]
        public Action ToggleOff;

        [UIToolkitEvent(typeof(Slider), "Value Changed")]
        public Action<float> SliderValueChanged;

        [Tooltip("Callbacks run after the link's own callback, in order, on the same event.")]
        public List<UIToolkitCallback> extraCallbacks = new List<UIToolkitCallback>();

        /// <summary>Keeps the extra callbacks on this chain's event (their param checks read actionParamType).</summary>
        public void SyncExtraCallbacks()
        {
            foreach (UIToolkitCallback extra in extraCallbacks)
            {
                if (extra == null) continue;
                extra.container = container;
                extra.actionName = actionName;
                extra.actionParamType = actionParamType;
            }
        }

        [NonSerialized] public VisualElement boundElement;
        [NonSerialized] public Action unbind;
    }

    [SerializeField]
    public List<UIToolkitActionChain> chain = new List<UIToolkitActionChain>();

    #region EVENT CATALOG
    static List<FieldInfo> eventFields;

    /// <summary>Every chain field marked with <see cref="UIToolkitEventAttribute"/>, in declaration order.</summary>
    public static IReadOnlyList<FieldInfo> EventFields
    {
        get
        {
            if (eventFields != null) return eventFields;
            eventFields = new List<FieldInfo>();
            foreach (FieldInfo field in typeof(UIToolkitActionChain).GetFields(BindingFlags.Instance | BindingFlags.Public))
                if (field.GetCustomAttribute<UIToolkitEventAttribute>() != null) eventFields.Add(field);
            return eventFields;
        }
    }

    /// <summary>The event field called <paramref name="name"/>, or null for "None"/unknown names.</summary>
    public static FieldInfo GetEventField(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        foreach (FieldInfo field in EventFields)
            if (field.Name == name) return field;
        return null;
    }
    #endregion

    #region LINKING
    public override void Initialize()
    {
        if (initialized) return;

        base.Initialize();
        initialized = true;

        for (int i = 0, imax = chain.Count; i < imax; i++)
        {
            UIToolkitActionChain ca = chain[i];
            if (!ca.enabled) continue;

            FieldInfo field = GetEventField(ca.actionName);
            if (field == null) continue;

            ca.SyncExtraCallbacks();
            Link(ca, ca, field);
            foreach (UIToolkitCallback extra in ca.extraCallbacks)
                if (extra != null) Link(ca, extra, field);
        }
    }

    /// <summary>Adds <paramref name="callback"/>'s target member to the owner chain's event delegate.</summary>
    void Link(UIToolkitActionChain owner, LinkerChain callback, FieldInfo field)
    {
        if (callback.callbackTarget == null) return;

        try
        {
            Delegate linked;

            // A param of a type LinkerCore has no slot for: called through the chain's LinkerParam.
            if (TryLinkCustomParam(callback, field, out Delegate custom))
                linked = custom;
            // Different params between event and callback, or a param set in the inspector: wrap the call.
            else if (callback.valid || callback.overrideParam || callback.collectionOverride)
                linked = string.IsNullOrEmpty(callback.actionParamType) ? DynamicVoidCall(callback) : DynamicMethodCall(callback, field);
            else
                linked = MatchingCall(callback, field);

            if (linked == null)
            {
                Debug.Log($"failed at {name}: {owner.element}.{owner.actionName}>{callback.callbackName}", gameObject);
                return;
            }

            Delegate existing = (Delegate)field.GetValue(owner);
            field.SetValue(owner, existing != null ? Delegate.Combine(existing, linked) : linked);
        }
        catch (Exception e)
        {
            Debug.Log($"failed at {name}: {owner.element}.{owner.actionName}>{callback.callbackName}\n{e}", gameObject);
        }
    }
    #endregion

    #region CUSTOM PARAM
    /// <summary>
    /// Builds the call for a callback taking a non-built-in param (Value mode only), shaped like the event's delegate.
    /// Returns false when the callback doesn't use a custom param; true with a null delegate when it does but can't be bound.
    /// </summary>
    static bool TryLinkCustomParam(LinkerChain callback, FieldInfo eventField, out Delegate linked)
    {
        linked = null;
        if (!(callback is UIToolkitLinkerChain chain) || chain.param == null || !UsesCustomParam(callback)) return false;
        if (!(callback.valid || callback.overrideParam) || callback.paramOverride != LinkerChain.ParamOverride.Value) return false;

        Type targetType = callback.callbackTarget.GetType();
        MemberInfo member = callback.callbackMemberType switch
        {
            0 => targetType.GetMethod(callback.callbackName, new[] { chain.param.ValueType }),
            1 => targetType.GetProperty(callback.callbackName),
            2 => targetType.GetField(callback.callbackName),
            _ => null,
        };

        Action call = member != null ? chain.param.Bind(callback.callbackTarget, member) : null;
        if (call != null) linked = IgnoreEventArg(call, eventField.FieldType);
        return true;
    }

    /// <summary>Wraps <paramref name="call"/> in the event's delegate type, dropping the event's own argument.</summary>
    static Delegate IgnoreEventArg(Action call, Type eventType)
    {
        if (eventType == typeof(Action)) return call;
        if (eventType == typeof(Action<bool>)) return (Action<bool>)(_ => call());
        if (eventType == typeof(Action<float>)) return (Action<float>)(_ => call());

        // Events added later with other argument types.
        MethodInfo ignore = typeof(UIToolkitActionLinker).GetMethod(nameof(IgnoreArg), BindingFlags.NonPublic | BindingFlags.Static);
        return (Delegate)ignore.MakeGenericMethod(eventType.GetGenericArguments()[0]).Invoke(null, new object[] { call });
    }

    static Action<TArg> IgnoreArg<TArg>(Action call) => _ => call();
    #endregion

    #region BINDING
    // UIDocument rebuilds its tree when it is re-enabled or its source changes, so handlers must move to the live
    // element. Instead of checking every link every frame, bindings are refreshed only when something can have changed:
    // on enable, and when a bound element leaves its panel (document disabled, tree rebuilt, UXML swapped). Until a
    // link finds an attached element (e.g. its document is still disabled) it is retried each frame; that check is a
    // few field reads while its document is inactive.
    bool refreshPending;
    EventCallback<DetachFromPanelEvent> onElementDetached;

    void OnEnable()
    {
        onElementDetached ??= _ => refreshPending = true;
        RefreshBindings();
    }

    void Update()
    {
        if (refreshPending) RefreshBindings();
    }

    void OnDisable()
    {
        for (int i = 0, imax = chain.Count; i < imax; i++)
            Unbind(chain[i]);
        refreshPending = false;
    }

    void RefreshBindings()
    {
        bool waiting = false;
        for (int i = 0, imax = chain.Count; i < imax; i++)
        {
            UIToolkitActionChain ca = chain[i];
            VisualElement element = null;
            if (ca.enabled && GetEventField(ca.actionName) != null)
            {
                UIDocument document = ca.element.document;
                if (document != null && document.isActiveAndEnabled)
                {
                    element = ca.element.GetElement();
                    // A detached element would never fire, and no detach event would tell us when it's replaced.
                    if (element != null && element.panel == null) element = null;
                }
                // No document assigned is a setup error, not something to wait for.
                if (element == null && document != null) waiting = true;
            }
            if (element == ca.boundElement) continue;

            Unbind(ca);
            if (element != null) Bind(ca, element);
        }
        refreshPending = waiting;
    }

    void Bind(UIToolkitActionChain ca, VisualElement element)
    {
        ca.boundElement = element;
        BindEvent(ca, element);

        // Leaving the panel means the document changed: look the elements up again then.
        Action unbindEvent = ca.unbind;
        EventCallback<DetachFromPanelEvent> detached = onElementDetached;
        element.RegisterCallback(detached);
        ca.unbind = () =>
        {
            unbindEvent?.Invoke();
            element.UnregisterCallback(detached);
        };
    }

    void BindEvent(UIToolkitActionChain ca, VisualElement element)
    {

        switch (ca.actionName)
        {
            case nameof(UIToolkitActionChain.ButtonClicked) when element is Button button:
            {
                Action handler = () => ca.ButtonClicked?.Invoke();
                button.clicked += handler;
                ca.unbind = () => button.clicked -= handler;
                break;
            }
            case nameof(UIToolkitActionChain.ToggleValueChanged) when element is Toggle toggle:
            {
                EventCallback<ChangeEvent<bool>> handler = e => { if (e.target == toggle) ca.ToggleValueChanged?.Invoke(e.newValue); };
                toggle.RegisterValueChangedCallback(handler);
                ca.unbind = () => toggle.UnregisterValueChangedCallback(handler);
                break;
            }
            case nameof(UIToolkitActionChain.ToggleOn) when element is Toggle toggle:
            {
                EventCallback<ChangeEvent<bool>> handler = e => { if (e.target == toggle && e.newValue) ca.ToggleOn?.Invoke(); };
                toggle.RegisterValueChangedCallback(handler);
                ca.unbind = () => toggle.UnregisterValueChangedCallback(handler);
                break;
            }
            case nameof(UIToolkitActionChain.ToggleOff) when element is Toggle toggle:
            {
                EventCallback<ChangeEvent<bool>> handler = e => { if (e.target == toggle && !e.newValue) ca.ToggleOff?.Invoke(); };
                toggle.RegisterValueChangedCallback(handler);
                ca.unbind = () => toggle.UnregisterValueChangedCallback(handler);
                break;
            }
            case nameof(UIToolkitActionChain.SliderValueChanged) when element is Slider slider:
            {
                EventCallback<ChangeEvent<float>> handler = e => { if (e.target == slider) ca.SliderValueChanged?.Invoke(e.newValue); }; // skip the input field's own change event
                slider.RegisterValueChangedCallback(handler);
                ca.unbind = () => slider.UnregisterValueChangedCallback(handler);
                break;
            }
            default:
                // Remembered anyway, so a wrong element type is reported once instead of every frame.
                Debug.LogWarning($"[{nameof(UIToolkitActionLinker)}] \"{ca.element}\" is a {element.GetType().Name}, which has no \"{ca.actionName}\" event.", this);
                break;
        }
    }

    static void Unbind(UIToolkitActionChain ca)
    {
        ca.unbind?.Invoke();
        ca.unbind = null;
        ca.boundElement = null;
    }
    #endregion
}
