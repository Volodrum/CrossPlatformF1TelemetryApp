using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace F1Telemetry.App.Views;

public partial class FuelSourcesPanel : UserControl
{
    public static readonly StyledProperty<bool> IsOpenProperty = AvaloniaProperty.Register<FuelSourcesPanel, bool>(nameof(IsOpen));

    public FuelSourcesPanel() => InitializeComponent();

    public bool IsOpen { get => GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }

    private void OnFold(object? sender, RoutedEventArgs e) => IsOpen = !IsOpen;
}
