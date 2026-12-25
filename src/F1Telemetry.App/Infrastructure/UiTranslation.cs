using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Data;
using F1Telemetry.App.Controls;
using F1Telemetry.Core.Localization;

namespace F1Telemetry.App.Infrastructure;

/// <summary>
/// Shows every text on screen in the app's language: each time a <see cref="TextBlock"/> or <see cref="Run"/> gets a text
/// (from markup, a binding, a style, a button's content, a tooltip), its translation (see <see cref="Loc"/>) replaces it
/// as the current value. The text's own source stays in place, so a binding that changes later is translated again.
/// Text boxes are left alone: what the user types is theirs. Where <see cref="Caps"/> is on, a text block's text is then
/// shown in capitals. The class <c>raw</c> marks a text that is already translated.
/// </summary>
public static class UiTranslation
{
    /// <summary>A text block's text in the app's language, before capitals: what it shows again if they are turned off.</summary>
    private static readonly AttachedProperty<string?> PlainProperty = AvaloniaProperty.RegisterAttached<TextBlock, string?>("Plain", typeof(UiTranslation));

    private static bool _installed;
    private static bool _applying;

    public static void Install()
    {
        if (_installed)
        {
            return;
        }

        _installed = true;
        TextBlock.TextProperty.Changed.AddClassHandler<TextBlock>((block, e) => Translate(block, TextBlock.TextProperty, e));
        Run.TextProperty.Changed.AddClassHandler<Run>((run, e) => Translate(run, Run.TextProperty, e));
        Window.TitleProperty.Changed.AddClassHandler<Window>((window, e) => Translate(window, Window.TitleProperty, e));
        // A text gets its words before it joins the button or tab that puts it in capitals; a tooltip's text leaves its
        // label's capitals behind.
        Caps.OnProperty.Changed.AddClassHandler<TextBlock>((block, _) =>
        {
            if (block.GetValue(PlainProperty) is { } plain)
            {
                Show(block, TextBlock.TextProperty, block.Text, Cased(block, plain));
            }
        });
    }

    private static void Translate(AvaloniaObject target, StyledProperty<string?> property, AvaloniaPropertyChangedEventArgs e)
    {
        if (_applying || e.Priority == BindingPriority.Animation)
        {
            return;
        }

        if (e.NewValue is not string text)
        {
            target.ClearValue(PlainProperty);
            return;
        }

        var shown = Loc.IsEnglish || target is TextBlock { Classes: var classes } && classes.Contains("raw") ? text : Loc.T(text);
        if (target is TextBlock block)
        {
            block.SetValue(PlainProperty, shown);
            shown = Cased(block, shown);
        }

        Show(target, property, text, shown);
    }

    private static string Cased(TextBlock block, string text) => Caps.GetOn(block) ? text.ToUpper(CultureInfo.InvariantCulture) : text;

    private static void Show(AvaloniaObject target, StyledProperty<string?> property, string? current, string shown)
    {
        if (shown == current)
        {
            return;
        }

        // Setting it raises the handlers again: that text is already as it should be.
        _applying = true;
        try
        {
            target.SetCurrentValue(property, shown);
        }
        finally
        {
            _applying = false;
        }
    }
}
