using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Lists;
using FormBuilder.Mobile.Core.Offline;
using FormBuilder.Mobile.Core.Session;
using Microsoft.Extensions.Time.Testing;

namespace FormBuilder.Mobile.Tests;

public sealed class SyncTests : IDisposable
{
    private static readonly BuildInfo Build = new("http://10.0.2.2:4200", AllowPlainHttp: true);
    private static readonly Uri Server = new("http://10.0.2.2:4200");
    private readonly string _folder = Directory.CreateTempSubdirectory("sync-").FullName;
    private readonly FakeCatalog _api = new();
    private readonly FakeTimeProvider _time = new(new(2026, 12, 30, 14, 5, 0, TimeSpan.Zero));
    private readonly OfflineStore _store;
    private readonly Connections _connections;
    private readonly SyncService _sync;
    private readonly List<string> _said = [];
    // Waits here before an answer.
    private Task _gate = Task.CompletedTask;

    public SyncTests()
    {
        _store = new(Path.Combine(_folder, "offline.db"), new MemoryStore());
        _connections = new(new CookieJar(new MemoryStore()), _ => new FakeHandler(request =>
        {
            _gate.Wait();
            return _api.Reply(request);
        }));
        var settings = new MemorySettings();
        _sync = new(_connections, settings, Build, _store, new(_connections, settings, Build, _store),
            new(_connections, settings, Build, _store, time: _time), _time);
        _sync.Announced += text => { lock (_said) _said.Add(text); };
    }

    public void Dispose()
    {
        _store.Dispose();
        Directory.Delete(_folder, true);
    }

    private string At => _time.GetUtcNow().ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture);

    private Task Answer(FakeCatalog.Form form) =>
        _store.SaveAsync(Server, form.Link, -1, [new(form.Log.Count, "2026-12-30T14:00:00Z", "ChangeAnswer", new JsonObject { ["name"] = "a", ["value"] = 1 })]);

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    [Fact]
    public async Task A_sync_that_worked_shows_its_time()
    {
        _api.Add("Ann");
        Assert.Equal((SyncState.NotYet, "Not synced yet"), (_sync.State, _sync.Text));
        await _sync.SyncAsync();
        Assert.Equal((SyncState.UpToDate, $"Up to date, {At}"), (_sync.State, _sync.Text));
        Assert.Empty(_said);
    }

    [Fact]
    public async Task The_button_shows_the_progress_and_a_second_tap_joins()
    {
        _api.Add("Ann", commands: 1);
        _api.Add("Bob", commands: 1);
        _api.Add("Not started, so there is nothing to load");
        var texts = new List<string>();
        _sync.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SyncService.Text)) lock (texts) texts.Add(_sync.Text); };
        var gate = new TaskCompletionSource();
        _gate = gate.Task;
        var first = _sync.SyncNowCommand.ExecuteAsync(null);
        Assert.Equal("Syncing", _sync.Text);
        var second = _sync.SyncAsync();
        gate.SetResult();
        await Task.WhenAll(first, second);
        // Two forms and their definition.
        Assert.Contains("Syncing 0 of 3", texts);
        Assert.Single(_api.Requests, r => r.EndsWith("/offline"));
        Assert.Equal([$"Up to date, {At}"], _said);
    }

    [Fact]
    public async Task Without_the_server_it_says_offline_and_what_waits()
    {
        var ann = _api.Add("Ann");
        var bob = _api.Add("Bob");
        await _sync.SyncAsync();
        _api.Offline = true;
        await _sync.SyncAsync();
        Assert.Equal((SyncState.Offline, "Offline"), (_sync.State, _sync.Text));
        Assert.Equal("The server does not answer.", _sync.Failure);
        await Answer(ann);
        _time.Advance(SyncService.Settle);
        await Until(() => _sync.Text == "Offline, 1 form waiting");
        await Answer(bob);
        _time.Advance(SyncService.Settle);
        await Until(() => _sync.Text == "Offline, 2 forms waiting");
        // Once, not for each form.
        Assert.Equal(["Offline"], _said);
    }

    [Fact]
    public async Task An_answer_that_is_sent_at_once_never_waits()
    {
        var ann = _api.Add("Ann");
        await _sync.SyncAsync();
        await Answer(ann);
        _time.Advance(SyncService.Settle / 2);
        await _store.SaveAsync(Server, ann.Link, 0, []);
        _time.Advance(SyncService.Settle);
        await Task.Delay(100);
        Assert.Equal(SyncState.UpToDate, _sync.State);
    }

    [Fact]
    public async Task A_form_waits_while_the_server_answers_but_does_not_store()
    {
        var ann = _api.Add("Ann");
        await _sync.SyncAsync();
        await Answer(ann);
        _api.Status = 500;
        await _sync.SyncAsync();
        Assert.Equal((SyncState.Waiting, "1 form waiting"), (_sync.State, _sync.Text));
    }

    [Fact]
    public async Task A_refused_form_needs_attention()
    {
        var ann = _api.Add("Ann");
        await _sync.SyncAsync();
        await Answer(ann);
        await _store.SetProblemAsync(Server, ann.Link, "Too large.");
        _time.Advance(SyncService.Settle);
        await Until(() => _sync.State == SyncState.Attention);
        Assert.Equal("1 form needs attention", _sync.Text);
    }

    [Fact]
    public async Task An_error_of_the_server_is_a_failed_sync()
    {
        _api.Status = 500;
        await _sync.SyncNowCommand.ExecuteAsync(null);
        Assert.Equal((SyncState.Failed, "Sync failed", "Not everything could be loaded."), (_sync.State, _sync.Text, _sync.Failure));
        Assert.Equal(["Sync failed"], _said);
    }

    [Fact]
    public async Task It_tries_again_less_and_less_often_and_then_every_five_minutes()
    {
        _api.Status = 500;
        await _sync.SyncAsync();
        foreach (var seconds in new[] { 2, 4, 8, 16, 32, 64, 128, 256, 300, 300 })
        {
            await Until(() => _sync.NextIn is not null);
            Assert.Equal(seconds, _sync.NextIn!.Value.TotalSeconds);
            _time.Advance(_sync.NextIn.Value);
        }
        _api.Status = null;
        await _sync.SyncAsync();
        Assert.Equal(SyncService.Every, _sync.NextIn);
    }

    [Fact]
    public async Task Hidden_it_does_nothing_and_it_syncs_when_it_shows_again()
    {
        await _sync.SyncAsync();
        _sync.SetVisible(false);
        _time.Advance(TimeSpan.FromHours(1));
        await Task.Delay(50);
        Assert.Single(_api.Requests);
        _sync.SetVisible(true);
        await Until(() => _api.Requests.Count == 2);
    }

    [Fact]
    public async Task The_server_is_back_when_any_request_reaches_it()
    {
        var ann = _api.Add("Ann");
        await _sync.SyncAsync();
        _api.Offline = true;
        await _sync.SyncAsync();
        _sync.SetVisible(false);
        _api.Add("Bob");
        _api.Offline = false;
        await _connections.Current!.Http.GetAsync($"/api/tenants/{ann.Link.Tenant}/forms/by-token/{ann.Link.Token}");
        await Until(() => _sync.State == SyncState.UpToDate && _sync.Failure is null);
        Assert.Equal(2, (await _store.SavedFormsAsync(Server, new(), 1, 25)).Total);
    }

    [Fact]
    public async Task Without_a_network_it_is_offline_at_once_and_with_one_it_syncs()
    {
        await _sync.SyncAsync();
        _sync.NetworkChanged(false);
        Assert.Equal(SyncState.Offline, _sync.State);
        _sync.NetworkChanged(true);
        await Until(() => _sync.State == SyncState.UpToDate);
    }

    [Fact]
    public async Task Another_server_is_synced_at_once()
    {
        await _sync.SyncAsync();
        _connections.Use(ServerAddress.Parse("http://10.0.2.2:4300", true));
        await Until(() => _api.Requests.Count == 2);
    }

    [Fact]
    public async Task The_page_lists_what_waits_and_what_needs_attention()
    {
        var ann = _api.Add("Ann", commands: 1);
        var bob = _api.Add("Bob");
        await _sync.SyncAsync();
        await Answer(ann);
        await Answer(bob);
        await _store.SetProblemAsync(Server, bob.Link, "Too large.");
        var navigator = new FakeNavigator();
        var page = new SyncViewModel(_sync, _connections, new MemorySettings(), Build, _store, navigator);
        await page.LoadCommand.ExecuteAsync(null);
        Assert.Equal(("2", true, true), (page.Saved, page.HasAttention, page.HasWaiting));
        Assert.Equal([("Bob", "Too large.")], page.Attention.Select(r => (r.Name, r.Detail)));
        Assert.Equal([("Ann", "Waiting to send")], page.Waiting.Select(r => (r.Name, r.Detail)));
        Assert.EndsWith(" MB", page.Space);
        Assert.Contains(At, page.LastSync);
        await page.OpenCommand.ExecuteAsync(page.Waiting[0]);
        Assert.Equal([(ann.Link, "Ann")], navigator.Opened);
    }

    [Fact]
    public async Task A_saved_list_marks_what_waits()
    {
        var ann = _api.Add("Ann");
        _api.Add("Bob");
        await _sync.SyncAsync();
        _api.Offline = true;
        var list = new FormListViewModel(_connections, new MemorySettings(), Build, new FakeNavigator(), _store);
        await list.LoadCommand.ExecuteAsync(null);
        Assert.Equal([("Bob", ""), ("Ann", "")], list.Items.Select(r => (r.Name, r.Unsent)));
        await Answer(ann);
        await list.SyncedAsync();
        Assert.Equal([("Bob", ""), ("Ann", "Waiting to send")], list.Items.Select(r => (r.Name, r.Unsent)));
        await _store.SaveAsync(Server, ann.Link, 0, []);
        await list.SyncedAsync();
        Assert.All(list.Items, r => Assert.Empty(r.Unsent));
        Assert.True(list.HasSavedNotice);
        _api.Offline = false;
        await _sync.SyncAsync();
        // The fake has no list of its own: it is enough that the list asked for one.
        await list.SyncedAsync();
        Assert.Contains(_api.Requests, r => r.Contains("/api/public/forms"));
    }
}
