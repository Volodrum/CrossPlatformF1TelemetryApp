using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace F1Telemetry.App.Controls;

/// <summary>
/// An ⓘ that explains a page or a panel in a tooltip, so instructions don't take the page's space. Hidden without text.
/// Template: Theme/Controls.axaml.
/// </summary>
public sealed class HelpTip : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<HelpTip, string?>(nameof(Text));

    static HelpTip()
    {
        ToolTip.ShowDelayProperty.OverrideDefaultValue<HelpTip>(150);
        IsVisibleProperty.OverrideDefaultValue<HelpTip>(false);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty)
        {
            var text = change.GetNewValue<string?>();
            IsVisible = !string.IsNullOrEmpty(text);
            ToolTip.SetTip(this, IsVisible ? new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 } : null);
            AutomationProperties.SetHelpText(this, text);
        }
    }
}

/// <summary>
/// The top of every page: a plate saying what it is about (<see cref="Eyebrow"/>) with a <see cref="Detail"/> beside it, the
/// title with an optional <see cref="HelpTip"/>, and on the right the page's own tools (its <see cref="ContentControl.Content"/>: unit switches and the like). Template: Theme/Controls.axaml.
/// </summary>
public sealed class PageHeader : ContentControl
{
    public static readonly StyledProperty<string?> EyebrowProperty =
        AvaloniaProperty.Register<PageHeader, string?>(nameof(Eyebrow));

    public static readonly StyledProperty<string?> DetailProperty =
        AvaloniaProperty.Register<PageHeader, string?>(nameof(Detail));

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<PageHeader, string?>(nameof(Title));

    public static readonly StyledProperty<string?> HelpProperty =
        AvaloniaProperty.Register<PageHeader, string?>(nameof(Help));

    public string? Eyebrow
    {
        get => GetValue(EyebrowProperty);
        set => SetValue(EyebrowProperty, value);
    }

    public string? Detail
    {
        get => GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Help
    {
        get => GetValue(HelpProperty);
        set => SetValue(HelpProperty, value);
    }
}
