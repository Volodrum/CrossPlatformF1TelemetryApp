using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace F1Telemetry.App.Views;

/// <summary>SESSION's LAPS: the laps by stint, and the ones picked to compare.</summary>
public partial class LapsView : UserControl
{
    public LapsView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDown);
    }

    /// <summary>Up and Down go from lap to lap, over the stints' headings.</summary>
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var step = e.Key switch { Key.Up => -1, Key.Down => 1, _ => 0 };
        if (step == 0 || e.KeyModifiers != KeyModifiers.None || e.Source is not Visual at)
        {
            return;
        }

        var rows = this.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "Row").ToList();
        var now = rows.FindIndex(r => r == at || r.IsVisualAncestorOf(at));
        if (now < 0)
        {
            return;
        }

        e.Handled = true;
        if (now + step >= 0 && now + step < rows.Count)
        {
            var row = rows[now + step];
            row.Focus(NavigationMethod.Directional);
            row.BringIntoView(new Rect(0, -row.Bounds.Height, row.Bounds.Width, 2 * row.Bounds.Height)); // not under its stint's heading
        }
    }
}
