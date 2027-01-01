using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Api;

namespace FormBuilder.Mobile.Core.Offline;

public enum SyncState { NotYet, UpToDate, Syncing, Offline, Waiting, Attention, Failed }

// Sends what waits, then loads what is new, and says how that stands: the top bar of every page and
// the Sync page show it. Properties change on background threads.
public sealed partial class SyncService : ObservableObject
{
    // While the app is on the screen. After a failure sooner, and then less and less often.
    internal static readonly TimeSpan Every = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(2);
    // An open form saves each answer and has it sent a moment later. That is not "waiting".
    internal static readonly TimeSpan Settle = TimeSpan.FromSeconds(1.5);

    private readonly Connections _connections;
    private readonly ISettings _settings;
    private readonly BuildInfo _build;
    private readonly OfflineStore _store;
    private readonly Outbox _outbox;
    private readonly Downloader _downloader;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private Task? _running;
    private ITimer? _next;
    private ITimer? _settle;
    // Null during a run, and while the app is hidden.
    internal TimeSpan? NextIn { get; private set; }
    private TimeSpan _wait = FirstRetry;
    private bool _visible = true;
    private SyncState _announced = SyncState.NotYet;
    private bool _asked;

    public SyncService(Connections connections, ISettings settings, BuildInfo build, OfflineStore store, Outbox outbox, Downloader downloader, TimeProvider? time = null)
    {
        (_connections, _settings, _build, _store, _outbox, _downloader) = (connections, settings, build, store, outbox, downloader);
        _time = time ?? TimeProvider.System;
        store.UnsentChanged += () =>
        {
            lock (_gate)
            {
                _settle?.Dispose();
                _settle = _time.CreateTimer(_ => _ = RefreshAsync(), null, Settle, Timeout.InfiniteTimeSpan);
            }
        };
        connections.ServerChanged += () => _ = SyncAsync();
        connections.Reach.PropertyChanged += (_, _) =>
        {
            Changed();
            Announce();
            // The server is back, as some other request found out.
            if (!connections.Reach.IsLost) _ = SyncAsync();
        };
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State), nameof(Text))]
    public partial bool IsSyncing { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State), nameof(Text))]
    public partial (int Done, int Total) Progress { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State), nameof(Text))]
    public partial DateTimeOffset? LastSync { get; private set; }

    // Forms with answers that the server does not have, and those of them that it refused.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State), nameof(Text))]
    public partial int Waiting { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State), nameof(Text))]
    public partial int Attention { get; private set; }

    // Why the last sync failed, null after one that worked.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State), nameof(Text), nameof(HasFailure))]
    public partial string? Failure { get; private set; }

    public bool HasFailure => Failure is not null;

    // After each sync and each change of what waits: a list may have to show something else.
    public event Action? Refreshed;

    public SyncState State =>
        IsSyncing ? SyncState.Syncing
        : Attention > 0 ? SyncState.Attention
        : _connections.Reach.IsLost ? SyncState.Offline
        : Waiting > 0 ? SyncState.Waiting
        : Failure is not null ? SyncState.Failed
        : LastSync is not null ? SyncState.UpToDate
        : SyncState.NotYet;

    public string Text => State switch
    {
        SyncState.Syncing => Progress.Total > 0 ? $"Syncing {Progress.Done} of {Progress.Total}" : "Syncing",
        SyncState.Attention => Attention == 1 ? "1 form needs attention" : $"{Attention} forms need attention",
        SyncState.Offline => Waiting > 0 ? $"Offline, {Forms(Waiting)} waiting" : "Offline",
        SyncState.Waiting => $"{Forms(Waiting)} waiting",
        SyncState.Failed => "Sync failed",
        SyncState.UpToDate => $"Up to date, {LastSync!.Value.ToLocalTime():HH:mm}",
        _ => "Not synced yet",
    };

    private static string Forms(int count) => count == 1 ? "1 form" : $"{count} forms";

    // For a screen reader: the states that last, each once, and what came of the Sync button.
    public event Action<string>? Announced;

    // The Sync button. A run in the background shows itself only once there is something to load:
    // without a connection it starts every few seconds.
    [RelayCommand]
    private async Task SyncNowAsync()
    {
        _asked = true;
        IsSyncing = true;
        await SyncAsync().ConfigureAwait(false);
        // Only news when the run was already at its end.
        IsSyncing = false;
        Announce();
    }

    // One at a time: a call during a run joins it. Never throws.
    public Task SyncAsync()
    {
        lock (_gate)
        {
            _next?.Dispose();
            _next = null;
            NextIn = null;
            return _running is { IsCompleted: false } ? _running : _running = Task.Run(RunAsync);
        }
    }

    // The network came or went, or the app came back: the waiting time after failures starts again.
    public void NetworkChanged(bool hasNetwork)
    {
        lock (_gate) _wait = FirstRetry;
        if (hasNetwork) _ = SyncAsync();
        else _connections.Reach.Report(true);
    }

    public void SetVisible(bool visible)
    {
        lock (_gate)
        {
            _visible = visible;
            _wait = FirstRetry;
            if (!visible)
            {
                _next?.Dispose();
                _next = null;
                return;
            }
        }
        _ = SyncAsync();
    }

    private async Task RunAsync()
    {
        var worked = false;
        try
        {
            await RefreshAsync().ConfigureAwait(false);
            // First, so that the download already holds what this phone sent.
            await _outbox.RunAsync().ConfigureAwait(false);
            worked = await _downloader.RunAsync((done, total) =>
            {
                Progress = (done, total);
                IsSyncing = true;
            }).ConfigureAwait(false);
        }
        finally
        {
            Failure = worked ? null
                : _connections.Reach.IsLost ? "The server does not answer."
                : _store.Failed ? "This phone cannot save the forms. Is its storage full?"
                : "Not everything could be loaded.";
            Progress = default;
            await RefreshAsync().ConfigureAwait(false);
            IsSyncing = false;
            Announce();
            Schedule(worked);
        }
    }

    private void Schedule(bool worked)
    {
        lock (_gate)
        {
            var wait = worked ? Every : _wait;
            _wait = worked ? FirstRetry : _wait * 2 < Every ? _wait * 2 : Every;
            _next?.Dispose();
            NextIn = _visible ? wait : null;
            _next = _visible ? _time.CreateTimer(_ => _ = SyncAsync(), null, wait, Timeout.InfiniteTimeSpan) : null;
        }
    }

    private async Task RefreshAsync()
    {
        try
        {
            var server = _connections.Saved(_settings, _build).Server.Origin;
            var unsent = await _store.UnsentFormsAsync(server).ConfigureAwait(false);
            LastSync = (await _store.LastSyncAsync(server).ConfigureAwait(false))?.At;
            Attention = unsent.Count(f => f.Problem is not null);
            Waiting = unsent.Count - Attention;
        }
        // No usable server address yet.
        catch (FormatException)
        {
        }
        Announce();
        Refreshed?.Invoke();
    }

    private void Announce()
    {
        var state = State;
        if (state is SyncState.Syncing || state == _announced && !_asked) return;
        // That all is well at the start is not worth a word.
        var isNews = _asked || _announced is not SyncState.NotYet || state is not SyncState.UpToDate;
        _asked = false;
        _announced = state;
        if (isNews) Announced?.Invoke(Text);
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(Text));
    }
}
