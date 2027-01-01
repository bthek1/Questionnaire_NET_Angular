using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Api;

namespace FormBuilder.Mobile.Core.Offline;

public sealed record UnsentRow(UnsentForm Form)
{
    public string Name => Form.Name is { Length: > 0 } name ? name : Form.TypeTitle ?? "A form";
    public string Detail => Form.Problem ?? (Form.IsCompleted ? "Completed. Waiting to send" : "Waiting to send");
}

// The Sync page: what the status in the top bar stands for.
public sealed partial class SyncViewModel(SyncService sync, Connections connections, ISettings settings, BuildInfo build, OfflineStore store, INavigator navigator) : ObservableObject
{
    public SyncService Sync => sync;

    [ObservableProperty]
    public partial string LastSync { get; private set; } = "";

    [ObservableProperty]
    public partial string Saved { get; private set; } = "";

    [ObservableProperty]
    public partial string Space { get; private set; } = "";

    public ObservableCollection<UnsentRow> Attention { get; } = [];
    public ObservableCollection<UnsentRow> Waiting { get; } = [];

    [ObservableProperty]
    public partial bool HasAttention { get; private set; }

    [ObservableProperty]
    public partial bool HasWaiting { get; private set; }

    [RelayCommand]
    private async Task LoadAsync()
    {
        var server = connections.Saved(settings, build).Server.Origin;
        var last = await store.LastSyncAsync(server);
        LastSync = last is { At: var at } ? $"{at.ToLocalTime():d MMM, HH:mm}" : "Never";
        Saved = (await store.SavedFormsAsync(server, new(), 1, 1)).Total.ToString(System.Globalization.CultureInfo.CurrentCulture);
        Space = $"{store.Size / 1_000_000.0:0.0} MB";
        var unsent = await store.UnsentFormsAsync(server);
        Show(Attention, unsent.Where(f => f.Problem is not null));
        Show(Waiting, unsent.Where(f => f.Problem is null));
        HasAttention = Attention.Count > 0;
        HasWaiting = Waiting.Count > 0;
    }

    private static void Show(ObservableCollection<UnsentRow> rows, IEnumerable<UnsentForm> forms)
    {
        rows.Clear();
        foreach (var form in forms) rows.Add(new(form));
    }

    [RelayCommand]
    private Task OpenAsync(UnsentRow row) =>
        row.Form is { Problem: not null, NeedsReview: false } ? navigator.OpenKeptAnswersAsync(row) : navigator.OpenFormAsync(row.Form.Link, row.Name);
}
