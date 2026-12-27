using Avalonia.Controls;

namespace F1Telemetry.App.Views;

public partial class HubEnergyPanel : UserControl
{
    public HubEnergyPanel()
    {
        InitializeComponent();

        // The map takes what the page has left: it keeps that size when the car model opens below it, and the page scrolls.
        var least = Map.MinHeight;
        Learned.PropertyChanged += (_, e) =>
        {
            if (e.Property == CarModelPanel.IsOpenProperty)
            {
                Map.MinHeight = Learned.IsOpen ? System.Math.Max(least, Map.Bounds.Height) : least;
            }
        };
    }
}
