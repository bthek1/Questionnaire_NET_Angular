using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Session;
using Microsoft.Kiota.Abstractions;

namespace FormBuilder.Mobile.Core.Lists;

public sealed record Choice(string Label, string Value);

// What the lists have in common: search, status and order, loaded a page at a time as the list
// scrolls. The rows are in the derived class, because a compiled binding needs their type.
public abstract partial class ListViewModel(Connections connections, ISettings settings, BuildInfo build) : ObservableObject
{
    protected Api.Form.Api.ApiRequestBuilder Api => connections.Saved(settings, build).Form.Api;
    public UserSession Session => connections.Session;

    public const int PageSize = 25;

    protected static readonly Choice Any = new("All", "");
    protected static readonly Choice NewestFirst = new("Newest first", "");
    protected static readonly Choice OldestFirst = new("Oldest first", "createdAt");
    protected static readonly Choice ByName = new("Name, A to Z", "name");
    protected static readonly Choice ByType = new("Type, A to Z", "typeTitle");

    private static readonly Choice OwnScope = new("Your organisation", "own");

    // For a signed-in user: the rows of the own organisation, private ones included, or the
    // public rows that everyone sees.
    public IReadOnlyList<Choice> ScopeChoices { get; } = [OwnScope, new("All organisations", "all")];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOwn), nameof(IsPublic))]
    public partial Choice Scope { get; set; } = OwnScope;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOwn), nameof(IsPublic))]
    public partial bool HasScopes { get; private set; }

    public bool IsOwn => HasScopes && Scope == OwnScope;
    public bool IsPublic => !IsOwn;

    public const string UnknownTenant = "Organisation not found.";

    // Set before the first load for the public list of one organisation; null lists all of them.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTenant), nameof(Intro))]
    public partial Guid? Tenant { get; set; }

    public bool HasTenant => Tenant is not null;
    public string Intro => Tenant is { } tenant ? $"The public {Kind} of organisation {tenant}." : "";

    // "forms" or "batteries", and the list that the organisation also has.
    protected abstract string Kind { get; }
    public abstract string OtherLabel { get; }
    protected abstract Task OpenOtherAsync(Guid tenant);

    [RelayCommand]
    private Task SeeOtherAsync() => Tenant is { } tenant ? OpenOtherAsync(tenant) : Task.CompletedTask;

    public abstract IReadOnlyList<Choice> StatusChoices { get; }
    public abstract IReadOnlyList<Choice> SortChoices { get; }
    public abstract string SearchLabel { get; }
    public abstract string EmptyText { get; }
    protected abstract string LoadError { get; }
    protected abstract int Count { get; }

    protected abstract void ClearRows();

    // Adds the rows of a page, unless cancelled by then, and returns the total of the server.
    protected abstract Task<int?> LoadRowsAsync(int page, CancellationToken cancel);

    // An empty parameter is left out of the URL.
    protected static string? Sent(string value) => value.Trim() is { Length: > 0 } text ? text : null;

    internal static TimeSpan SearchDelay { get; set; } = TimeSpan.FromMilliseconds(300);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(HasNoMatches))]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(HasNoMatches))]
    public partial Choice Status { get; set; } = Any;

    [ObservableProperty]
    public partial Choice Sort { get; set; } = NewestFirst;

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

    // The rows were replaced; the page scrolls to the top.
    public event Action? FirstPageLoaded;

    public bool HasError => Error is not null;

    private bool Filtered => Search.Trim().Length > 0 || Status.Value != "";
    private bool Settled => !IsLoading && Error is null && Total == 0 && _loaded;

    public bool IsEmpty => Settled && !Filtered;
    public bool HasNoMatches => Settled && Filtered;

    private bool _loaded;
    private int _page;
    private Guid? _userId;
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
        Status = Any;
    }

    // Called by the list as its end comes into view.
    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (IsLoading || Error is not null || Count >= Total) return;
        await LoadPageAsync(_page + 1, _load?.Token ?? CancellationToken.None);
    }

    // A row's status may change while it is open, so the list loads again on return. It also does
    // after signing in or out, which gives other rows.
    public bool NeedsReload { get; protected set; }

    [RelayCommand]
    private Task ReturnAsync()
    {
        if (!NeedsReload && Session.User?.Id == _userId) return Task.CompletedTask;
        NeedsReload = false;
        return LoadFirstPageAsync();
    }

    // A picker writes null while it leaves the screen.
    partial void OnScopeChanged(Choice value)
    {
        if (HasScopes && value is not null) _ = LoadFirstPageAsync();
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
    private async Task LoadFirstPageAsync()
    {
        _load?.Cancel();
        var load = _load = new CancellationTokenSource();
        ClearRows();
        Total = 0;
        _page = 0;
        Error = null;
        IsLoading = true;
        try
        {
            _ = Api;
        }
        catch (FormatException)
        {
            Error = LoadError;
            IsLoading = false;
            return;
        }
        await Session.LoadAsync();
        if (load.IsCancellationRequested) return;
        _userId = Session.User?.Id;
        HasScopes = Tenant is null && _userId is not null;
        if (!HasScopes) Scope = OwnScope;
        await LoadPageAsync(1, load.Token);
    }

    private async Task LoadPageAsync(int page, CancellationToken cancel)
    {
        IsLoading = true;
        Error = null;
        try
        {
            var total = await LoadRowsAsync(page, cancel);
            if (cancel.IsCancellationRequested) return;
            Total = total ?? Count;
            _page = page;
            _loaded = true;
            if (page == 1) FirstPageLoaded?.Invoke();
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e) when (e is HttpRequestException or ApiException or FormatException or TaskCanceledException)
        {
            if (cancel.IsCancellationRequested) return;
            // The session has ended: the visitor's list, as after a new start.
            if (IsOwn && !Session.IsSignedIn)
            {
                await LoadFirstPageAsync();
                return;
            }
            Error = Tenant is not null && e is ApiException { ResponseStatusCode: 404 } ? UnknownTenant : LoadError;
        }
        finally
        {
            if (!cancel.IsCancellationRequested) IsLoading = false;
        }
    }
}
