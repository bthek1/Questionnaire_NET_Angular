using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Api.Form.Models;
using FormBuilder.Mobile.Core.Bridge;
using Microsoft.Kiota.Abstractions;

namespace FormBuilder.Mobile.Core.Lists;

public sealed record Choice(string Label, string Value);

public sealed record FormRow(string Name, string TypeTitle, FormStatus Status, Guid? TenantId, Guid? ShareToken)
{
    public string StatusLabel => Status.Label();

    // The public list blanks the share token of a submitted form, and only the share link opens one.
    public bool CanOpen => Status != FormStatus.Submitted && TenantId is not null && ShareToken is { } t && t != Guid.Empty;

    internal static FormRow From(FormDto dto) => new(
        dto.Name ?? "",
        dto.FormType?.Title ?? "",
        FormStatuses.Of(dto.StartedAt, dto.SubmittedAt),
        dto.TenantId,
        dto.ShareToken);
}

// The public forms of every organisation, as /forms shows them to a visitor: search, status and
// order, loaded a page at a time as the list scrolls.
public sealed partial class FormListViewModel(Connections connections, ISettings settings, BuildInfo build, INavigator navigator) : ObservableObject
{
    public const int PageSize = 25;

    public static IReadOnlyList<Choice> Statuses { get; } =
    [
        new("All", ""),
        .. Enum.GetValues<FormStatus>().Select(s => new Choice(s.Label(), s.Query())),
    ];

    // FORM_SORTS in the web app.
    public static IReadOnlyList<Choice> Sorts { get; } =
    [
        new("Newest first", ""),
        new("Oldest first", "createdAt"),
        new("Last submitted", "-submittedAt"),
        new("Name, A to Z", "name"),
        new("Type, A to Z", "typeTitle"),
    ];

    internal static TimeSpan SearchDelay { get; set; } = TimeSpan.FromMilliseconds(300);

    public ObservableCollection<FormRow> Items { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(HasNoMatches))]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(HasNoMatches))]
    public partial Choice Status { get; set; } = Statuses[0];

    [ObservableProperty]
    public partial Choice Sort { get; set; } = Sorts[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(HasNoMatches))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool IsRefreshing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(IsEmpty), nameof(HasNoMatches))]
    public partial string? Error { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(HasNoMatches))]
    public partial int Total { get; set; }

    public bool HasError => Error is not null;

    private bool Filtered => Search.Trim().Length > 0 || Status.Value != "";
    private bool Settled => !IsLoading && Error is null && Total == 0 && _loaded;

    public bool IsEmpty => Settled && !Filtered;
    public bool HasNoMatches => Settled && Filtered;

    private bool _loaded;
    private int _page;
    private CancellationTokenSource? _load;
    private CancellationTokenSource? _typing;

    [RelayCommand]
    private Task LoadAsync() => LoadFirstPageAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        try
        {
            await LoadFirstPageAsync();
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private void ClearFilters()
    {
        Search = "";
        Status = Statuses[0];
    }

    // Called by the list as its end comes into view.
    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (IsLoading || Error is not null || Items.Count >= Total) return;
        await LoadPageAsync(_page + 1, _load?.Token ?? CancellationToken.None);
    }

    // The row's status may change while the form is open, so the list loads again on return.
    public bool NeedsReload { get; private set; }

    [RelayCommand]
    private async Task OpenAsync(FormRow row)
    {
        if (!row.CanOpen) return;
        NeedsReload = true;
        await navigator.OpenFormAsync(new ShareLink(row.TenantId!.Value, row.ShareToken!.Value), row.Name);
    }

    [RelayCommand]
    private Task ReturnAsync()
    {
        if (!NeedsReload) return Task.CompletedTask;
        NeedsReload = false;
        return LoadFirstPageAsync();
    }

    partial void OnStatusChanged(Choice value) => _ = LoadFirstPageAsync();

    partial void OnSortChanged(Choice value) => _ = LoadFirstPageAsync();

    partial void OnSearchChanged(string value) => _ = SearchAfterTypingAsync();

    private async Task SearchAfterTypingAsync()
    {
        _typing?.Cancel();
        _typing = new CancellationTokenSource();
        var typing = _typing.Token;
        try
        {
            await Task.Delay(SearchDelay, typing);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await LoadFirstPageAsync();
    }

    // A new first page replaces any load still running, so an old answer never shows.
    private Task LoadFirstPageAsync()
    {
        _load?.Cancel();
        _load = new CancellationTokenSource();
        Items.Clear();
        Total = 0;
        _page = 0;
        return LoadPageAsync(1, _load.Token);
    }

    private async Task LoadPageAsync(int page, CancellationToken cancel)
    {
        IsLoading = true;
        Error = null;
        try
        {
            var api = connections.Saved(settings, build);
            var result = await api.Form.Api.Public.Forms.GetAsync(c =>
            {
                c.QueryParameters.Page = page;
                c.QueryParameters.PageSize = PageSize;
                if (Search.Trim() is { Length: > 0 } search) c.QueryParameters.Search = search;
                if (Status.Value != "") c.QueryParameters.Status = Status.Value;
                if (Sort.Value != "") c.QueryParameters.Sort = Sort.Value;
            }, cancel);
            if (cancel.IsCancellationRequested) return;
            foreach (var dto in result?.Items ?? []) Items.Add(FormRow.From(dto));
            Total = result?.Total ?? Items.Count;
            _page = page;
            _loaded = true;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e) when (e is HttpRequestException or ApiException or FormatException or TaskCanceledException)
        {
            if (cancel.IsCancellationRequested) return;
            Error = "Could not load the forms.";
        }
        finally
        {
            if (!cancel.IsCancellationRequested) IsLoading = false;
        }
    }
}
