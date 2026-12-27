using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using F1Telemetry.App.ViewModels;

namespace F1Telemetry.App.Views;

public partial class LapDetailView : UserControl
{
    /// <summary>The page is on screen: it takes the keyboard when it appears.</summary>
    public static readonly StyledProperty<bool> IsShownProperty = AvaloniaProperty.Register<LapDetailView, bool>(nameof(IsShown));

    private LapDetailViewModel? _page;

    public LapDetailView()
    {
        InitializeComponent();
        Focusable = true;

        // Tunnelling, so the arrows change the lap instead of moving along the chart tabs.
        AddHandler(KeyDownEvent, OnPageKeyDown, RoutingStrategies.Tunnel);
        Others.Flyout!.Opened += (_, _) => _ = _page?.ListOthersAsync();
    }

    /// <summary>Another tab starts at its first row; another lap keeps the place.</summary>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_page is not null)
        {
            _page.PropertyChanged -= OnPagePropertyChanged;
            _page.Others.Picked -= CloseOthers;
        }

        _page = DataContext as LapDetailViewModel;
        if (_page is not null)
        {
            _page.PropertyChanged += OnPagePropertyChanged;
            _page.Others.Picked += CloseOthers;
        }
    }

    private void CloseOthers()
    {
        Others.Flyout!.Hide();
        Focus();
    }

    private void OnPagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LapDetailViewModel.SelectedTab))
        {
            Rows.Offset = default;
        }
    }

    public bool IsShown
    {
        get => GetValue(IsShownProperty);
        set => SetValue(IsShownProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsShownProperty && IsShown)
        {
            // Once it is visible: a hidden control can't take focus.
            Dispatcher.UIThread.Post(() => Focus(), DispatcherPriority.Background);
        }
    }

    /// <summary>← and → change the lap picked last, 1 to 5 the chart tab. Esc is the window's.</summary>
    private void OnPageKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || DataContext is not LapDetailViewModel vm
            || Others.Flyout!.IsOpen)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Left or Key.Right:
                KeepFocus();
                vm.StepCommand.Execute(e.Key == Key.Left ? -1 : 1);
                break;
            case >= Key.D1 and <= Key.D5:
                KeepFocus();
                vm.SelectTabCommand.Execute(e.Key - Key.D1);
                break;
            case >= Key.NumPad1 and <= Key.NumPad5:
                KeepFocus();
                vm.SelectTabCommand.Execute(e.Key - Key.NumPad1);
                break;
            default:
                return;
        }

        e.Handled = true;

        // The page itself holds the keyboard: the rows, and whatever in them had the focus, are replaced with the lap or the tab.
        void KeepFocus() => Focus();
    }
}
