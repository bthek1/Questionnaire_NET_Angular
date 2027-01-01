using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Api;

namespace FormBuilder.Mobile.Core.Offline;

// A form that the server refused: why, and the answers that are only on this phone.
public sealed partial class KeptAnswersViewModel(Connections connections, ISettings settings, BuildInfo build, OfflineStore store, INavigator navigator) : ObservableObject
{
    private UnsentRow? _row;

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string Reason { get; private set; } = "";

    public ObservableCollection<KeptAnswer> Answers { get; } = [];

    public async Task ShowAsync(UnsentRow row)
    {
        _row = row;
        (Title, Reason) = (row.Name, row.Detail);
        Answers.Clear();
        foreach (var answer in await store.KeptAnswersAsync(Server, row.Form.Link)) Answers.Add(answer);
    }

    private Uri Server => connections.Saved(settings, build).Server.Origin;

    // It can work now: after signing in, for a private form.
    [RelayCommand]
    private Task OpenAsync() => _row is { } row ? navigator.OpenFormAsync(row.Form.Link, row.Name) : Task.CompletedTask;

    public Task DeleteAsync() => _row is { } row ? store.DiscardAsync(Server, row.Form.Link) : Task.CompletedTask;
}
