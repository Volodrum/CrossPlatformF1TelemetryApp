using CommunityToolkit.Mvvm.ComponentModel;

namespace F1Telemetry.App.ViewModels;

/// <summary>One figure of a strip of key facts (see <see cref="Views.KeyFactsStrip"/>). A click opens the page it is read from.</summary>
public abstract partial class KeyFact(string label) : ObservableObject
{
    public const string Loading = "…";
    public const string None = "—";

    [ObservableProperty] public partial string Label { get; internal set; } = label;

    /// <summary>The page a click opens, as the strip's command takes it.</summary>
    public abstract object Opens { get; }

    [ObservableProperty] public partial string Value { get; private set; } = Loading;

    [ObservableProperty] public partial string Note { get; private set; } = "";

    /// <summary>Why there is no figure; null when there is one.</summary>
    [ObservableProperty] public partial string? Tip { get; private set; }

    public void Show(string value, string note) => (Value, Note, Tip) = (value, note, null);

    public void ShowNone(string reason) => (Value, Note, Tip) = (None, "", reason.Length > 0 ? reason : null);

    public void ShowLoading() => (Value, Note, Tip) = (Loading, "", null);
}
