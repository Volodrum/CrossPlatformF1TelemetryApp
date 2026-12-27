using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using F1Telemetry.App.ViewModels;

namespace F1Telemetry.App.Views;

/// <summary>The picked laps' cards and a box for each lap of the session.</summary>
public partial class LapStrip : UserControl
{
    private LapStripViewModel? _strip;
    private bool _revealsAll;

    public LapStrip()
    {
        InitializeComponent();

        // The wheel moves the boxes sideways: there is nothing above or below them.
        BoxScroll.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (BoxScroll.Extent.Width > BoxScroll.Viewport.Width && e.KeyModifiers == KeyModifiers.None)
            {
                BoxScroll.Offset = BoxScroll.Offset.WithX(BoxScroll.Offset.X - (e.Delta.X + e.Delta.Y) * 60);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_strip is not null)
        {
            _strip.RevealRequested -= Reveal;
        }

        _strip = DataContext as LapStripViewModel;
        if (_strip is not null)
        {
            _strip.RevealRequested += Reveal;
            _strip.Fit(Bounds.Width);
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        _strip?.Fit(e.NewSize.Width);
    }

    private void Reveal(bool all)
    {
        _revealsAll |= all;
        Dispatcher.UIThread.Post(RevealNow, DispatcherPriority.Background); // once the boxes have their places
    }

    private void RevealNow()
    {
        var all = _revealsAll;
        _revealsAll = false;
        if (_strip is not { Boxes.Count: > 0 } strip || BoxScroll.Viewport.Width <= 0)
        {
            return;
        }

        var picked = strip.Boxes.Index().Where(b => b.Item.IsPicked).OrderBy(b => b.Item.Letter, StringComparer.Ordinal).ToList();
        if (picked.Count == 0)
        {
            return;
        }

        var (step, room) = (strip.BoxesWidth / strip.Columns, BoxScroll.Viewport.Width);
        var last = picked[^1].Index % strip.Columns;
        var (first, end) = (picked.Min(b => b.Index % strip.Columns), picked.Max(b => b.Index % strip.Columns) + 1);
        if (!all || (end - first) * step > room)
        {
            (first, end) = (last, last + 1);
        }

        var offset = Math.Min(BoxScroll.Offset.X, first * step);
        BoxScroll.Offset = BoxScroll.Offset.WithX(Math.Max(offset, end * step - room));
    }
}
