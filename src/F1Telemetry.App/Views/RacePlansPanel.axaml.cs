using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using F1Telemetry.App.ViewModels;

namespace F1Telemetry.App.Views;

public partial class RacePlansPanel : UserControl
{
    /// <summary>The start fuel beside the plans, and where it comes from: on the hub's page, where the race is planned.</summary>
    public static readonly StyledProperty<bool> ShowsFuelProperty = AvaloniaProperty.Register<RacePlansPanel, bool>(nameof(ShowsFuel));

    public RacePlansPanel() => InitializeComponent();

    public bool ShowsFuel { get => GetValue(ShowsFuelProperty); set => SetValue(ShowsFuelProperty, value); }

    private void OnMorePlans(object? sender, RoutedEventArgs e)
    {
        if (DataContext is RacePlansViewModel plans)
        {
            plans.ShowAllPlans = !plans.ShowAllPlans;
        }
    }
}
