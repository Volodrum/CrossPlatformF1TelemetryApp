using Avalonia.Controls;
using F1Telemetry.App.ViewModels;

namespace F1Telemetry.App.Views;

public partial class SessionListPanel : UserControl
{
    public SessionListPanel()
    {
        InitializeComponent();

        // A track's title stands among the sessions but isn't one: it can't be selected, and Up and Down pass over it.
        List.ContainerPrepared += (_, e) =>
        {
            var isTrack = List.Items[e.Index] is SessionGroupViewModel;
            e.Container.Classes.Set("track", isTrack);
            e.Container.Focusable = !isTrack;
        };
    }
}
