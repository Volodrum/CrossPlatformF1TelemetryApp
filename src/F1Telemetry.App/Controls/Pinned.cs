using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace F1Telemetry.App.Controls;

/// <summary>
/// A heading in a scrolling page that stays at the top while its parent is scrolled through, and leaves with its end. It is moved, not
/// laid out again, so it needs a background of its own.
/// </summary>
public static class Pinned
{
    public static readonly AttachedProperty<bool> IsPinnedProperty = AvaloniaProperty.RegisterAttached<Control, bool>("IsPinned", typeof(Pinned));

    static Pinned() => IsPinnedProperty.Changed.AddClassHandler<Control>((heading, e) =>
    {
        if (e.NewValue is true)
        {
            Follow(heading);
        }
    });

    public static bool GetIsPinned(Control control) => control.GetValue(IsPinnedProperty);

    public static void SetIsPinned(Control control, bool value) => control.SetValue(IsPinnedProperty, value);

    private static void Follow(Control heading)
    {
        var move = new TranslateTransform();
        (heading.RenderTransform, heading.ZIndex) = (move, 1);
        ScrollViewer? page = null;
        heading.AttachedToVisualTree += (_, _) =>
        {
            page = heading.FindAncestorOfType<ScrollViewer>();
            if (page is not null)
            {
                page.ScrollChanged += Place;
            }

            Place(null, null);
        };
        heading.DetachedFromVisualTree += (_, _) =>
        {
            if (page is not null)
            {
                page.ScrollChanged -= Place;
                page = null;
            }
        };

        void Place(object? sender, ScrollChangedEventArgs? e)
        {
            if (page is not null && heading.GetVisualParent() is Control parent && parent.TranslatePoint(new Point(0, heading.Bounds.Y), page) is { } at)
            {
                move.Y = Math.Clamp(-at.Y, 0, Math.Max(0, parent.Bounds.Height - heading.Bounds.Bottom));
            }
        }
    }
}
