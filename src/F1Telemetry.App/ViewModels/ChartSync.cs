namespace F1Telemetry.App.ViewModels;

/// <summary>
/// Shared x range and cursor for a group of <c>TelemetryPlot</c>s on the same x axis (the charts of one lap):
/// zooming or panning one moves the others, and the pointer's position shows as a cursor line on all of them.
/// Set it on a container with <c>TelemetryPlot.Sync</c>; every chart inside inherits it.
/// </summary>
public sealed class ChartSync
{
    /// <summary>The x range the user zoomed or panned to; null = each chart shows its whole lap.</summary>
    public (double Left, double Right)? XRange { get; private set; }

    /// <summary>The whole x range, when the charts share a fixed one (the lap page); null = each has its own.</summary>
    public (double Left, double Right)? FullRange { get; private set; }

    /// <summary>What is in view: the zoom as far as it lies inside <see cref="FullRange"/>, else all of it.</summary>
    public (double Left, double Right)? View
    {
        get
        {
            if (FullRange is not { } full || XRange is not { } zoom)
            {
                return XRange ?? FullRange;
            }

            var (left, right) = (Math.Max(zoom.Left, full.Left), Math.Min(zoom.Right, full.Right));
            return right > left ? (left, right) : full;
        }
    }

    /// <summary>The x value under the pointer in one of the charts; null when the pointer is outside them all.</summary>
    public double? CursorX { get; private set; }

    /// <summary>Raised with the chart that changed the range (null after <see cref="Reset"/>).</summary>
    public event Action<object?>? XRangeChanged;

    /// <summary>Raised with the chart the pointer is over.</summary>
    public event Action<object?>? CursorChanged;

    public void SetXRange(object source, double left, double right)
    {
        if (XRange is { } current && Math.Abs(current.Left - left) < 1e-9 && Math.Abs(current.Right - right) < 1e-9)
        {
            return;
        }

        // Zoomed all the way out is no zoom: the next lap, a little longer or shorter, then shows whole too.
        if (FullRange is { } full && left <= full.Left + (full.Right - full.Left) * 1e-4 && right >= full.Right - (full.Right - full.Left) * 1e-4)
        {
            if (XRange is null)
            {
                return;
            }

            XRange = null;
        }
        else
        {
            XRange = (left, right);
        }

        XRangeChanged?.Invoke(source);
    }

    /// <summary>The whole range of another lap; a zoom stays.</summary>
    public void SetFullRange(double left, double right)
    {
        FullRange = (left, right);
        XRangeChanged?.Invoke(null);
    }

    /// <summary>Back to the whole range; the cursor stays.</summary>
    public void ShowAll()
    {
        XRange = null;
        XRangeChanged?.Invoke(null);
    }

    public void SetCursor(object source, double? x)
    {
        if (CursorX == x)
        {
            return;
        }

        CursorX = x;
        CursorChanged?.Invoke(source);
    }

    /// <summary>A new lap or x axis: every chart goes back to its whole lap, and the cursor goes.</summary>
    public void Reset()
    {
        XRange = null;
        CursorX = null;
        XRangeChanged?.Invoke(null);
        CursorChanged?.Invoke(null);
    }
}
