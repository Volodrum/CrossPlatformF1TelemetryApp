using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using F1Telemetry.Core.Energy;

namespace F1Telemetry.App.ViewModels;

/// <summary>One straight-line fit of the car model.</summary>
public sealed record FitTile(string Title, string DragArea, string Efficiency, string Quality);

/// <summary>
/// What the car model learned from every lap at a track: the deploy map, the energy along the lap and the straight-line
/// fits. Its charts are built once it is opened.
/// </summary>
public sealed partial class CarModelViewModel : ObservableObject
{
    private ErsCarModel? _model;
    private bool _built;

    [ObservableProperty] public partial bool IsOpen { get; set; }
    [ObservableProperty] public partial bool HasModel { get; set; }
    [ObservableProperty] public partial string Header { get; set; } = "";
    [ObservableProperty] public partial string Note { get; set; } = "";
    [ObservableProperty] public partial ChartModel? DeployChart { get; set; }
    [ObservableProperty] public partial ChartModel? AlongLapChart { get; set; }

    public ObservableCollection<FitTile> Fits { get; } = [];

    public bool HasDeployChart => DeployChart is not null;
    public bool HasAlongLapChart => AlongLapChart is not null;

    partial void OnIsOpenChanged(bool value) => Build();
    partial void OnDeployChartChanged(ChartModel? value) => OnPropertyChanged(nameof(HasDeployChart));
    partial void OnAlongLapChartChanged(ChartModel? value) => OnPropertyChanged(nameof(HasAlongLapChart));

    /// <summary>Shows a track's model; nothing without one, or when it has no lap.</summary>
    public void Show(ErsCarModel? model, string trackName)
    {
        _model = model is { Laps: > 0 } ? model : null;
        _built = false;
        HasModel = _model is not null;
        Header = _model is null ? "" : $"CAR MODEL · {trackName.ToUpperInvariant()} · {Core.Games.GameCatalog.FormatName(_model.Format)} · LEARNED FROM {_model.Laps} LAPS";
        Note = _model is null ? ""
            : _model.HasPowerData
                ? "What each deploy mode delivers by speed, where the lap harvests and spends energy, and how the car accelerates on the straights. "
                  + "The lap plans are built on this model, and it gets better with every lap you record here."
                : "The deploy map and straight-line fit need ICE and MGU-K power, recorded from this version on. Re-import older captures with f1tel reimport to add it.";
        (DeployChart, AlongLapChart) = (null, null);
        Fits.Clear();
        Build();
    }

    private void Build()
    {
        if (!IsOpen || _built || _model is not { } model)
        {
            return;
        }

        _built = true;
        DeployChart = model.Deploy.Curves.Count == 0 ? null : new ChartModel("MGU-K output by speed (kW) · full throttle, charge in the battery, overtake override off",
            [.. model.Deploy.Curves.Select(c => new ChartSeries($"{DeployModes.Letter(c.Mode)} · {DeployModes.Name(c.Mode)}", Palette.DeployModeHex[Math.Clamp(c.Mode, 0, 3)],
                [.. c.Points.Select(p => p.SpeedKmh + ErsModelBuilder.SpeedBand / 2.0)], [.. c.Points.Select(p => p.PowerW / 1000)], MarkerSize: 6))],
            XLabel: "Speed (km/h)",
            Markers: [.. model.Deploy.Curves.Where(c => c.FadeFromKmh is not null)
                .Select(c => new ChartMarker(c.FadeFromKmh!.Value, Palette.DeployModeHex[Math.Clamp(c.Mode, 0, 3)], $"{DeployModes.Name(c.Mode)} fades from {c.FadeFromKmh} km/h"))]);

        AlongLapChart = model.AlongLap.Count == 0 ? null : new ChartModel("Energy along the lap (kJ per 50 m) · average lap",
        [
            new ChartSeries("Harvested", "#2EE88F", [.. model.AlongLap.Select(b => b.From)], [.. model.AlongLap.Select(b => b.HarvestedJ / 1000)], Step: true),
            new ChartSeries("Deployed", "#4DB5FF", [.. model.AlongLap.Select(b => b.From)], [.. model.AlongLap.Select(b => b.DeployedJ / 1000)], Step: true),
        ]);

        var lowestDrag = model.StraightLine.Count > 1 ? model.StraightLine.MinBy(f => f.DragArea) : null;
        foreach (var fit in model.StraightLine)
        {
            var title = model.Format == Protocol.GameFormat.F1_26
                ? $"ACTIVE AERO {fit.Aero}" + (fit == lowestDrag ? " · LOW DRAG" : "")
                : fit.Aero == 0 ? "DRS CLOSED" : "DRS OPEN";
            Fits.Add(new FitTile(title,
                fit.DragArea.ToString("0.00", CultureInfo.InvariantCulture),
                (fit.Efficiency * 100).ToString("0", CultureInfo.InvariantCulture),
                $"R² {fit.RSquared.ToString("0.00", CultureInfo.InvariantCulture)} · ±{fit.RmsError.ToString("0.0", CultureInfo.InvariantCulture)} m/s² · {fit.Samples:N0} samples"));
        }
    }
}
