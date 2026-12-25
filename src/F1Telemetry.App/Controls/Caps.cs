using Avalonia;
using Avalonia.Controls;

namespace F1Telemetry.App.Controls;

/// <summary>
/// <c>Caps.On</c>: the texts in this element are shown in capitals, as the GSL website sets its titles, labels, tabs and main
/// buttons. Inherited, so a control theme can set it for whatever text it is given. Applied after the translation
/// (<see cref="Infrastructure.UiTranslation"/>), so markup and translations keep the ordinary spelling.
/// </summary>
public sealed class Caps
{
    public static readonly AttachedProperty<bool> OnProperty = AvaloniaProperty.RegisterAttached<Caps, Control, bool>("On", inherits: true);

    private Caps()
    {
    }

    public static bool GetOn(Control control) => control.GetValue(OnProperty);

    public static void SetOn(Control control, bool value) => control.SetValue(OnProperty, value);
}
