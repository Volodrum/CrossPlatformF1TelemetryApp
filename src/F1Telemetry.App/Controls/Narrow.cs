using Avalonia;
using Avalonia.Controls;

namespace F1Telemetry.App.Controls;

/// <summary>
/// Layouts for a small window: below a width a control gets the class "narrow" (in a low window "low"), and a grid can also change its columns or
/// put its children under each other.
/// </summary>
public static class Narrow
{
    /// <summary>The control's own width from which the usual layout is used (px).</summary>
    public static readonly AttachedProperty<double> BelowProperty = AvaloniaProperty.RegisterAttached<Control, double>("Below", typeof(Narrow));

    /// <summary>The window's height under which a control gets the class "low" (px).</summary>
    public static readonly AttachedProperty<double> LowUnderProperty = AvaloniaProperty.RegisterAttached<Control, double>("LowUnder", typeof(Narrow));

    /// <summary>A grid's columns while it is narrow.</summary>
    public static readonly AttachedProperty<string?> ColumnsProperty = AvaloniaProperty.RegisterAttached<Grid, string?>("Columns", typeof(Narrow));

    /// <summary>A grid's children go under each other, one a row, while it is narrow.</summary>
    public static readonly AttachedProperty<bool> StacksProperty = AvaloniaProperty.RegisterAttached<Grid, bool>("Stacks", typeof(Narrow));

    /// <summary>What a grid was like before it was changed.</summary>
    private static readonly AttachedProperty<Usual?> UsualProperty = AvaloniaProperty.RegisterAttached<Grid, Usual?>("Usual", typeof(Narrow));

    static Narrow()
    {
        BelowProperty.Changed.AddClassHandler<Control>((control, _) =>
        {
            control.SizeChanged -= OnSizeChanged;
            control.SizeChanged += OnSizeChanged;
        });
        LowUnderProperty.Changed.AddClassHandler<Control>((control, _) => FollowWindow(control));
    }

    public static double GetLowUnder(Control control) => control.GetValue(LowUnderProperty);

    public static void SetLowUnder(Control control, double value) => control.SetValue(LowUnderProperty, value);

    private static void FollowWindow(Control control)
    {
        TopLevel? window = null;
        control.AttachedToVisualTree += (_, _) =>
        {
            window = TopLevel.GetTopLevel(control);
            if (window is not null)
            {
                window.SizeChanged += Look;
                control.Classes.Set("low", window.ClientSize.Height < GetLowUnder(control));
            }
        };
        control.DetachedFromVisualTree += (_, _) =>
        {
            if (window is not null)
            {
                window.SizeChanged -= Look;
                window = null;
            }
        };

        void Look(object? sender, SizeChangedEventArgs e) => control.Classes.Set("low", e.NewSize.Height < GetLowUnder(control));
    }

    public static double GetBelow(Control control) => control.GetValue(BelowProperty);

    public static void SetBelow(Control control, double value) => control.SetValue(BelowProperty, value);

    public static string? GetColumns(Grid grid) => grid.GetValue(ColumnsProperty);

    public static void SetColumns(Grid grid, string? value) => grid.SetValue(ColumnsProperty, value);

    public static bool GetStacks(Grid grid) => grid.GetValue(StacksProperty);

    public static void SetStacks(Grid grid, bool value) => grid.SetValue(StacksProperty, value);

    private static void OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        var control = (Control)sender!;
        var narrow = e.NewSize.Width < GetBelow(control);
        if (e.NewSize.Width <= 0 || control.Classes.Contains("narrow") == narrow)
        {
            return;
        }

        control.Classes.Set("narrow", narrow);
        if (control is not Grid grid)
        {
            return;
        }

        if (narrow)
        {
            grid.SetValue(UsualProperty, new Usual(grid.ColumnDefinitions.ToString(), grid.RowDefinitions.ToString(), grid.RowSpacing,
                GetStacks(grid) ? [.. grid.Children.Select(c => (Grid.GetRow(c), Grid.GetColumn(c)))] : []));
            if (GetColumns(grid) is { } columns)
            {
                grid.ColumnDefinitions = ColumnDefinitions.Parse(columns);
            }

            if (GetStacks(grid))
            {
                grid.ColumnDefinitions = ColumnDefinitions.Parse("*");
                grid.RowDefinitions = RowDefinitions.Parse(string.Join(",", grid.Children.Select(_ => "Auto")));
                grid.RowSpacing = grid.ColumnSpacing;
                for (var i = 0; i < grid.Children.Count; i++)
                {
                    Grid.SetRow(grid.Children[i], i);
                    Grid.SetColumn(grid.Children[i], 0);
                }
            }
        }
        else if (grid.GetValue(UsualProperty) is { } usual)
        {
            grid.ColumnDefinitions = ColumnDefinitions.Parse(usual.Columns);
            grid.RowDefinitions = RowDefinitions.Parse(usual.Rows);
            grid.RowSpacing = usual.RowSpacing;
            for (var i = 0; i < usual.Places.Count; i++)
            {
                Grid.SetRow(grid.Children[i], usual.Places[i].Row);
                Grid.SetColumn(grid.Children[i], usual.Places[i].Column);
            }
        }
    }

    /// <param name="Places">Where its children were, when they are put under each other; the others' places are their styles' to change.</param>
    private sealed record Usual(string Columns, string Rows, double RowSpacing, IReadOnlyList<(int Row, int Column)> Places);
}
