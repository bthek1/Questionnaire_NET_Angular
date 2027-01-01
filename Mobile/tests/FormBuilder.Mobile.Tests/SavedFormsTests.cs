using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Bridge;
using FormBuilder.Mobile.Core.Lists;
using FormBuilder.Mobile.Core.Offline;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Tests;

// The API of the open public forms, with the paging of OfflineController.
public sealed class FakeCatalog
{
    public sealed class Form(Guid tenant, Guid type, string name)
    {
        public ShareLink Link { get; } = new(tenant, Guid.NewGuid());
        public Guid Type { get; } = type;
        public string Name { get; } = name;
        public List<StoredCommand> Log { get; } = [];
    }

    public static readonly Guid Tenant = Guid.NewGuid();
    public Dictionary<Guid, (string Title, string Version, string Json)> Types { get; } = [];
    public List<Form> Forms { get; } = [];
    public HashSet<Guid> Unread { get; } = [];
    public List<string> Requests { get; } = [];
    // Commands per answer.
    public int Room { get; set; } = 1000;
    // Fails the request with this number, from 1.
    public int FailAt { get; set; }
    public bool Offline { get; set; }
    public int? Status { get; set; }

    private readonly Lock _gate = new();

    public Form Add(string name, int commands = 0, string title = "Mood", Guid? tenant = null)
    {
        var type = Types.FirstOrDefault(t => t.Value.Title == title).Key;
        if (type == Guid.Empty) Types[type = Guid.NewGuid()] = (title, "2026-01-01T00:00:00Z", $$"""{"title":"{{title}}"}""");
        var form = new Form(tenant ?? Tenant, type, name);
        for (var i = 0; i < commands; i++) Answer(form, $"q{i}", i);
        Forms.Insert(0, form);
        return form;
    }

    public static void Answer(Form form, string name, JsonNode value) => form.Log.Add(new(form.Log.Count,
        DateTimeOffset.UnixEpoch.AddMilliseconds(form.Log.Count).ToString("O"), "ChangeAnswer", new JsonObject { ["name"] = name, ["value"] = value }));

    private string Tag() => $"\"{string.Join('-', Forms.Select(f => $"{f.Link.Token:N}{f.Log.Count}"))}{string.Join('-', Types.Values.Select(t => t.Version))}{Unread.Count}\"";

    public HttpResponseMessage Reply(HttpRequestMessage request)
    {
        lock (_gate)
        {
            if (Offline) throw new HttpRequestException("offline");
            if (Status is { } status) return new((HttpStatusCode)status);
            var path = request.RequestUri!.PathAndQuery;
            Requests.Add($"{request.Method} {path}");
            if (Requests.Count == FailAt) throw new HttpRequestException("connection lost");
            if (path == "/api/public/offline") return Manifest(request);
            if (path == "/api/public/offline/content") return Content(JsonNode.Parse(request.Content!.ReadAsStringAsync().Result)!);
            var form = Forms.FirstOrDefault(f => path.Contains(f.Link.Token.ToString()));
            if (form is null) return new(HttpStatusCode.NotFound);
            if (path.EndsWith("/prior-answers")) return FakeHandler.Json("{\"answers\":{\"from\":\"server\"}}");
            var after = path.Contains("after=") ? int.Parse(path.Split("after=")[1]) : -1;
            return FakeHandler.Json(path.Contains("/commands") ? new JsonArray([.. form.Log.Where(c => c.Seq > after).Select(c => c.ToJson())]).ToJsonString() : "{\"name\":\"from the server\"}");
        }
    }

    private HttpResponseMessage Manifest(HttpRequestMessage request)
    {
        var tag = new System.Net.Http.Headers.EntityTagHeaderValue(Tag());
        if (request.Headers.IfNoneMatch.Contains(tag)) return new(HttpStatusCode.NotModified);
        var read = Forms.Where(f => !Unread.Contains(f.Link.Tenant)).ToList();
        var answer = FakeHandler.Json(JsonSerializer.Serialize(new OfflineManifest(
            [.. read.Select(f => f.Type).Distinct().Select(t => new ManifestType(t, Tenant, Types[t].Title, Types[t].Version))],
            [.. read.Select(f => new ManifestForm(f.Link.Token, f.Link.Tenant, f.Type, f.Name, "2026-01-01T00:00:00Z", f.Log.Count > 0 ? "2026-01-02T00:00:00Z" : null, f.Log.Count > 0 ? f.Log[^1].Seq : null))],
            [.. Unread]), JsonSerializerOptions.Web));
        answer.Headers.ETag = tag;
        return answer;
    }

    private HttpResponseMessage Content(JsonNode asked)
    {
        var room = Room;
        var later = new JsonArray();
        var forms = new JsonArray();
        foreach (var form in asked["forms"]!.AsArray().Select(f => (After: (int?)f!["after"] ?? -1, Form: Forms.FirstOrDefault(x => x.Link.Token == (Guid)f["token"]!)))
            .Where(f => f.Form is not null).OrderBy(f => f.Form!.Log.Count - f.After))
        {
            var log = form.Form!.Log.Where(c => c.Seq > form.After).ToList();
            if (room == 0 || room < Room && log.Count > room)
            {
                later.Add(form.Form.Link.Token);
                continue;
            }
            var sent = log.Take(room).ToList();
            room -= sent.Count;
            forms.Add(new JsonObject { ["token"] = form.Form.Link.Token, ["complete"] = sent.Count == log.Count, ["commands"] = new JsonArray([.. sent.Select(c => c.ToJson())]) });
        }
        var types = new JsonArray([.. asked["types"]!.AsArray().Select(t => (Guid)t!["id"]!).Where(Types.ContainsKey)
            .Select(t => new JsonObject { ["id"] = t, ["version"] = Types[t].Version, ["formJson"] = JsonNode.Parse(Types[t].Json) })]);
        return FakeHandler.Json(new JsonObject { ["types"] = types, ["forms"] = forms, ["later"] = later, ["unreadTenants"] = new JsonArray() }.ToJsonString());
    }
}

[Collection(PatienceCollection.Name)]
public sealed class SavedFormsTests : IDisposable
{
    private static readonly BuildInfo Build = new("http://10.0.2.2:4200", AllowPlainHttp: true);
    private static readonly Uri Server = new("http://10.0.2.2:4200");
    private readonly string _folder = Directory.CreateTempSubdirectory("saved-").FullName;
    private readonly FakeCatalog _api = new();
    private readonly OfflineStore _store;
    private readonly Connections _connections;
    private readonly Downloader _downloader;
    private readonly Outbox _outbox;
    private readonly List<string> _log = [];
    private readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider _time = new(new(2026, 12, 30, 14, 5, 0, TimeSpan.Zero));

    public SavedFormsTests()
    {
        _store = new(Path.Combine(_folder, "offline.db"), new MemoryStore(), _log.Add);
        _connections = new(new CookieJar(new MemoryStore()), _ => new FakeHandler(_api.Reply));
        _downloader = new(_connections, new MemorySettings(), Build, _store, _log.Add, _time);
        _outbox = new(_connections, new MemorySettings(), Build, _store, _log.Add);
    }

    public void Dispose()
    {
        _store.Dispose();
        Directory.Delete(_folder, true);
    }

    private async Task<int> Saved(FakeCatalog.Form form) =>
        await _store.SavedCommandsAsync(Server, form.Link) is { } json ? JsonNode.Parse(json)!.AsArray().Count : -1;

    private async Task<string[]> Names(SavedQuery query) => [.. (await _store.SavedFormsAsync(Server, query, 1, 25)).Forms.Select(f => f.Name)];

    [Fact]
    public async Task The_first_run_brings_everything_and_the_next_one_only_asks()
    {
        var (empty, started) = (_api.Add("empty"), _api.Add("started", commands: 3));
        Assert.True(await _downloader.RunAsync());

        Assert.Equal(["GET /api/public/offline", "POST /api/public/offline/content"], _api.Requests);
        Assert.Equal((0, 3), (await Saved(empty), await Saved(started)));
        var form = JsonNode.Parse((await _store.SavedFormAsync(Server, started.Link))!)!;
        Assert.Equal(("started", "Mood", "Mood"), ((string?)form["name"], (string?)form["formType"]!["title"], (string?)form["formType"]!["formJson"]!["title"]));
        Assert.Null(form["submittedAt"]);

        _time.Advance(TimeSpan.FromHours(1));
        Assert.True(await _downloader.RunAsync());
        Assert.Equal(3, _api.Requests.Count);
        Assert.Equal(15, (await _store.LastSyncAsync(Server))!.Value.At.Hour);
        Assert.Empty(_log);
    }

    [Fact]
    public async Task Later_runs_load_new_commands_new_definitions_and_drop_what_is_gone()
    {
        var (gone, kept) = (_api.Add("gone", 2, title: "Old"), _api.Add("kept", 2));
        await _downloader.RunAsync();
        _api.Forms.Remove(gone);
        FakeCatalog.Answer(kept, "new", 1);
        _api.Types[kept.Type] = ("Mood 2", "2026-02-01T00:00:00Z", "{\"title\":\"new\"}");
        Assert.True(await _downloader.RunAsync());

        Assert.Equal((-1, 3), (await Saved(gone), await Saved(kept)));
        Assert.Equal("new", (string?)JsonNode.Parse((await _store.SavedFormAsync(Server, kept.Link))!)!["formType"]!["formJson"]!["title"]);
        Assert.Equal(["kept"], await Names(new()));
    }

    [Fact]
    public async Task A_form_stays_while_its_tenant_is_unread_or_answers_wait_here()
    {
        var (unread, waiting) = (_api.Add("unread", tenant: Guid.NewGuid()), _api.Add("waiting", 1));
        await _downloader.RunAsync();
        await _store.SaveAsync(Server, waiting.Link, 0, [new(1, "2026-01-01T00:00:00Z", "CloseForm", [])]);
        _api.Unread.Add(unread.Link.Tenant);
        _api.Forms.Remove(waiting);
        await _downloader.RunAsync();
        Assert.Equal((0, 1), (await Saved(unread), await Saved(waiting)));

        await _store.ForgetAsync(Server, waiting.Link);
        Assert.Equal(-1, await Saved(waiting));
    }

    [Fact]
    public async Task Small_logs_come_first_and_a_long_one_in_parts()
    {
        var (large, small) = (_api.Add("large", 25), _api.Add("small", 2));
        _api.Room = 10;
        Assert.True(await _downloader.RunAsync());
        Assert.Equal((25, 2), (await Saved(large), await Saved(small)));
        Assert.Equal(5, _api.Requests.Count);
    }

    [Fact]
    public async Task An_interrupted_run_goes_on_and_a_part_of_a_log_does_not_open()
    {
        var large = _api.Add("large", 25);
        _api.Room = 10;
        _api.FailAt = 4;
        Assert.False(await _downloader.RunAsync());
        Assert.Equal(-1, await Saved(large));
        Assert.Null(await _store.LastSyncAsync(Server));
        Assert.Empty(await Names(new()));

        _api.Requests.Clear();
        _api.FailAt = 0;
        Assert.True(await _downloader.RunAsync());
        Assert.Equal(25, await Saved(large));
        // The manifest, and the last 5: not the first 20 again.
        Assert.Equal(2, _api.Requests.Count);
    }

    [Fact]
    public async Task More_forms_than_one_request_takes()
    {
        for (var i = 0; i < 250; i++) _api.Add($"form {i}", 1);
        Assert.True(await _downloader.RunAsync());
        Assert.Equal(4, _api.Requests.Count);
        Assert.Equal(250, (await _store.SavedFormsAsync(Server, new(), 1, 25)).Total);
    }

    [Fact]
    public async Task Calls_during_a_run_join_it_and_a_failure_is_no_exception()
    {
        _api.Offline = true;
        Assert.False(await _downloader.RunAsync());
        _api.Offline = false;
        _api.Status = 503;
        Assert.False(await _downloader.RunAsync());
    }

    [Fact]
    public async Task The_saved_list_has_the_filters_and_orders_of_the_server()
    {
        var other = Guid.NewGuid();
        _api.Add("b oldest", 1);
        _api.Add("100% done");
        _api.Add("A newest", title: "Sleep", tenant: other);
        await _downloader.RunAsync();

        Assert.Equal(["A newest", "100% done", "b oldest"], await Names(new()));
        Assert.Equal(["b oldest", "100% done", "A newest"], await Names(new(Sort: "createdAt")));
        Assert.Equal(["100% done", "A newest", "b oldest"], await Names(new(Sort: "name")));
        Assert.Equal(["100% done", "b oldest", "A newest"], await Names(new(Sort: "typeTitle")));
        Assert.Equal(["A newest"], await Names(new(Search: "SLEEP ")));
        Assert.Equal(["100% done"], await Names(new(Search: "%")));
        Assert.Equal(["A newest"], await Names(new(Tenant: other)));
        Assert.Equal(["b oldest"], await Names(new(Status: "in_progress")));
        Assert.Equal(["A newest", "100% done"], await Names(new(Status: "pending")));
        Assert.Empty(await Names(new(Status: "submitted")));

        var form = _api.Forms.Single(f => f.Name == "100% done");
        await _store.SaveAsync(Server, form.Link, -1, [new(0, "2026-01-01T00:00:00Z", "StartForm", [])]);
        Assert.Equal(["100% done", "b oldest"], await Names(new(Status: "in_progress")));
        var second = await _store.SavedFormsAsync(Server, new(), 2, 1);
        Assert.Equal(["100% done"], second.Forms.Select(f => f.Name));
        Assert.Equal(3, second.Total);
    }

    [Fact]
    public async Task Confirmed_commands_join_the_saved_log_only_without_a_gap()
    {
        var form = _api.Add("form", 2);
        await _downloader.RunAsync();
        StoredCommand Own(int seq) => new(seq, "2026-01-01T00:00:00Z", "ChangeAnswer", new() { ["name"] = "own", ["value"] = seq });

        await _store.SaveAsync(Server, form.Link, 1, [Own(2), Own(3)]);
        await _store.SaveAsync(Server, form.Link, 2, []);
        Assert.Equal(3, await Saved(form));
        var log = JsonNode.Parse((await _store.SavedCommandsAsync(Server, form.Link))!)!.AsArray();
        Assert.Equal(("own", true), ((string?)log[2]!["payload"]!["name"], (bool)log[2]!["mine"]!));

        // Someone else's 4 is not here, so 5 must wait for the next sync.
        await _store.SaveAsync(Server, form.Link, 4, [Own(5)], replace: true);
        await _store.SaveAsync(Server, form.Link, 5, []);
        Assert.Equal(3, await Saved(form));
        // A form that is not in the manifest, as a private one, is never kept.
        var secret = new ShareLink(Guid.NewGuid(), Guid.NewGuid());
        await _store.AddStoredAsync(Server, secret, "[{\"seq\":0}]", -1);
        Assert.Null(await _store.SavedCommandsAsync(Server, secret));
        Assert.False(_store.Failed);
    }

    // Found in a form from before the numbers were checked.
    [Fact]
    public async Task A_log_that_has_a_gap_on_the_server_opens_too()
    {
        var form = _api.Add("form", 4);
        form.Log.RemoveAt(1);
        await _downloader.RunAsync();
        Assert.Equal(3, await Saved(form));
        await _store.AddStoredAsync(Server, form.Link, "[{\"seq\":9}]", 8);
        Assert.Equal(3, await Saved(form));
        await _store.AddStoredAsync(Server, form.Link, "[{\"seq\":3},{\"seq\":9}]", 2);
        Assert.Equal(4, await Saved(form));
    }

    private (SurveyBridge, Func<string, string, Task<JsonElement>>) Open(ShareLink link)
    {
        var sent = new List<JsonElement>();
        var bridge = new SurveyBridge(_connections.Saved(new MemorySettings(), Build), link, m => { lock (sent) sent.Add(JsonDocument.Parse(m).RootElement); }, _log.Add, outbox: _outbox);
        var id = 0;
        return (bridge, async (method, rest) =>
        {
            var n = ++id;
            await bridge.HandleAsync(JsonSerializer.Serialize(new { type = "http", id = n, method, url = $"/api/tenants/{link.Tenant}/forms/by-token/{link.Token}{rest}" }));
            lock (sent) return sent.Single(m => m.GetProperty("type").GetString() == "http" && m.GetProperty("id").GetInt32() == n);
        });
    }

    private static (int, string) Answer(JsonElement m) => (m.GetProperty("status").GetInt32(), m.GetProperty("body").GetString()!);

    [Theory]
    [InlineData(null)]
    [InlineData(502)]
    public async Task Without_the_server_the_bridge_answers_from_the_phone(int? status)
    {
        var form = _api.Add("form", 2);
        await _downloader.RunAsync();
        (_api.Offline, _api.Status) = (status is null, status);
        var (bridge, ask) = Open(form.Link);
        using var _ = bridge;

        Assert.Contains("\"title\":\"Mood\"", Answer(await ask("GET", "")).Item2);
        Assert.Equal(2, JsonNode.Parse(Answer(await ask("GET", "/commands")).Item2)!.AsArray().Count);
        Assert.Equal((200, "{\"answers\":{}}"), Answer(await ask("GET", "/prior-answers")));
        // What is new, and everything that writes, needs the server: the page tries again.
        Assert.Equal(status ?? 0, Answer(await ask("GET", "/commands?after=1")).Item1);
        Assert.Equal(status ?? 0, Answer(await ask("POST", "/commands")).Item1);
    }

    [Fact]
    public async Task A_form_that_is_not_on_the_phone_fails_as_before()
    {
        _api.Offline = true;
        var (bridge, ask) = Open(new(Guid.NewGuid(), Guid.NewGuid()));
        using var _ = bridge;
        foreach (var rest in new[] { "", "/commands", "/prior-answers" }) Assert.Equal(0, Answer(await ask("GET", rest)).Item1);
    }

    [Fact]
    public async Task With_the_server_the_bridge_uses_its_answers_and_keeps_the_log()
    {
        var form = _api.Add("form", 2);
        await _downloader.RunAsync();
        FakeCatalog.Answer(form, "new", 1);
        var (bridge, ask) = Open(form.Link);
        using var _ = bridge;
        Assert.Contains("from the server", Answer(await ask("GET", "")).Item2);
        Assert.Contains("server", Answer(await ask("GET", "/prior-answers")).Item2);
        await ask("GET", "/commands");
        Assert.Equal(3, await Saved(form));
        FakeCatalog.Answer(form, "newer", 1);
        await ask("GET", "/commands?after=2");
        Assert.Equal(4, await Saved(form));
    }

    private FormListViewModel List() => new(_connections, new MemorySettings(), Build, new FakeNavigator(), _store);

    [Fact]
    public async Task The_list_shows_saved_forms_when_the_server_does_not_answer()
    {
        for (var i = 0; i < 30; i++) _api.Add($"form {i}", i % 2);
        await _downloader.RunAsync();
        _api.Offline = true;
        var list = List();
        await list.LoadCommand.ExecuteAsync(null);

        Assert.Equal((25, 30), (list.Items.Count, list.Total));
        Assert.StartsWith("Offline. These forms were saved on this phone on 30 Dec, ", list.SavedNotice);
        Assert.False(list.HasError);
        Assert.Equal([FormStatus.InProgress, FormStatus.Pending], list.Items.Take(2).Select(r => r.Status));
        Assert.True(list.Items[0].CanOpen);
        await list.LoadMoreCommand.ExecuteAsync(null);
        Assert.Equal(30, list.Items.Select(r => r.Name).Distinct().Count());

        list.Status = FormListViewModel.Statuses.Single(s => s.Value == "submitted");
        await Until(() => list.HasNoMatches);
        Assert.EndsWith("Submitted forms need a connection.", list.SavedNotice);

        // The server's list replaces it once it answers again.
        _api.Offline = false;
        list.Status = FormListViewModel.Statuses[0];
        await Until(() => !list.IsLoading);
        Assert.False(list.HasSavedNotice);
    }

    [Fact]
    public async Task The_list_fails_as_before_without_saved_forms()
    {
        _api.Offline = true;
        var list = List();
        await list.LoadCommand.ExecuteAsync(null);
        Assert.Equal("Could not load the forms.", list.Error);
        Assert.False(list.HasSavedNotice);
    }

    // Wi-Fi without a way to the server: no request fails, and none is answered.
    [Fact]
    public async Task Nobody_waits_long_for_a_server_that_says_nothing()
    {
        var form = _api.Add("form", 2);
        await _downloader.RunAsync();
        var patience = Reach.Patience;
        Reach.Patience = TimeSpan.FromMilliseconds(100);
        try
        {
            var silent = new Connections(new CookieJar(new MemoryStore()), _ => new SilentHandler());
            var list = new FormListViewModel(silent, new MemorySettings(), Build, new FakeNavigator(), _store);
            await list.LoadCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("form", Assert.Single(list.Items).Name);

            var sent = new List<string>();
            using var bridge = new SurveyBridge(silent.Saved(new MemorySettings(), Build), form.Link, sent.Add, _log.Add, outbox: _outbox);
            await bridge.HandleAsync($$"""{"type":"http","id":1,"method":"GET","url":"/api/tenants/{{form.Link.Tenant}}/forms/by-token/{{form.Link.Token}}"}""").WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Contains("\"status\":200", Assert.Single(sent));
        }
        finally
        {
            Reach.Patience = patience;
        }
    }

    private sealed class SilentHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            await Task.Delay(Timeout.Infinite, cancel);
            throw new InvalidOperationException();
        }
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(20);
        Assert.True(done());
    }
}
