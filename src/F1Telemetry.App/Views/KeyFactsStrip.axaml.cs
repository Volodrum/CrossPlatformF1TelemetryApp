using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using F1Telemetry.App.ViewModels;

namespace F1Telemetry.App.Views;

/// <summary>Four figures side by side over the pages they are from (the hub's track, a session). A click opens the page.</summary>
public partial class KeyFactsStrip : UserControl
{
    public static readonly StyledProperty<IReadOnlyList<KeyFact>?> FactsProperty = AvaloniaProperty.Register<KeyFactsStrip, IReadOnlyList<KeyFact>?>(nameof(Facts));

    /// <summary>Opens a page; it is given <see cref="KeyFact.Opens"/>.</summary>
    public static readonly StyledProperty<ICommand?> OpenProperty = AvaloniaProperty.Register<KeyFactsStrip, ICommand?>(nameof(Open));

    public KeyFactsStrip() => InitializeComponent();

    public IReadOnlyList<KeyFact>? Facts
    {
        get => GetValue(FactsProperty);
        set => SetValue(FactsProperty, value);
    }

    public ICommand? Open
    {
        get => GetValue(OpenProperty);
        set => SetValue(OpenProperty, value);
    }
}
