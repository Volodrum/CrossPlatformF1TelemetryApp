using Avalonia.Controls;
using Avalonia.Interactivity;
using F1Telemetry.App.ViewModels;

namespace F1Telemetry.App.Views;

public partial class RacePlansPanel : UserControl
{
    public RacePlansPanel() => InitializeComponent();

    private void OnMorePlans(object? sender, RoutedEventArgs e)
    {
        if (DataContext is RacePlansViewModel plans)
        {
            plans.ShowAllPlans = !plans.ShowAllPlans;
        }
    }
}
