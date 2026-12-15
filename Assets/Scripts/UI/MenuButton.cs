using UnityEngine.UIElements;

/// <summary>
/// Themed menu button: a Button holding its own Label, so the hover style can move the text independently of the
/// background (see Menu.uss: <c>.menu-button:hover</c> tweens the colour, <c>.menu-button:hover &gt; .menu-button__label</c>
/// sends the text up). The animation is a USS transition, run by the panel with no per-frame script.
///
/// UXML: <c>&lt;MenuButton label="Machine Parts" target-page="page-machine-parts" /&gt;</c>
/// </summary>
[UxmlElement]
public partial class MenuButton : Button
{
    public const string MenuButtonUssClassName = "menu-button";
    public const string LabelUssClassName = MenuButtonUssClassName + "__label";
    public const string SecondaryUssClassName = MenuButtonUssClassName + "--secondary";
    public const string DangerUssClassName = MenuButtonUssClassName + "--danger";

    /// <summary><see cref="targetPage"/> value that returns to the previous page.</summary>
    public const string BackPage = "back";

    readonly Label labelElement;

    /// <summary>Text shown on the button.</summary>
    [UxmlAttribute]
    public string label
    {
        get => labelElement.text;
        set => labelElement.text = value;
    }

    /// <summary>
    /// Name of the menu page this button opens (handled by <see cref="MenuController"/>), or "back".
    /// Empty: the button is an item or action, handled by its name.
    /// </summary>
    [UxmlAttribute]
    public string targetPage { get; set; }

    public MenuButton()
    {
        AddToClassList(MenuButtonUssClassName);

        // Pointer-only: no keyboard/gamepad focus navigation (it would also react to WASD, used to move the view).
        focusable = false;

        labelElement = new Label { name = "label", pickingMode = PickingMode.Ignore };
        labelElement.AddToClassList(LabelUssClassName);
        Add(labelElement);
    }
}
