using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace F1Telemetry.App.Views;

public partial class TuneView : UserControl
{
    public TuneView()
    {
        InitializeComponent();
        Halves.SizeChanged += (_, _) => Page.VerticalScrollBarVisibility = Halves.Classes.Contains("narrow") ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
    }
}
