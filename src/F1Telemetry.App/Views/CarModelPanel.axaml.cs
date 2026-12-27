using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using F1Telemetry.App.ViewModels;

namespace F1Telemetry.App.Views;

public partial class CarModelPanel : UserControl
{
    public static readonly StyledProperty<bool> IsOpenProperty = AvaloniaProperty.Register<CarModelPanel, bool>(nameof(IsOpen));

    public CarModelPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Tell();
    }

    public bool IsOpen { get => GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsOpenProperty)
        {
            Tell();
        }
    }

    /// <summary>The charts are built once the panel is open.</summary>
    private void Tell()
    {
        if (DataContext is CarModelViewModel model)
        {
            model.IsOpen = IsOpen;
        }
    }

    private void OnFold(object? sender, RoutedEventArgs e) => IsOpen = !IsOpen;
}
