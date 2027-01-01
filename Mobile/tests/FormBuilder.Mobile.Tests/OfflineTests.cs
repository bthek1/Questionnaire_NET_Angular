using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Bridge;
using FormBuilder.Mobile.Core.Offline;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Tests;

public class CommandMergeTests
{
    public static TheoryData<string> Cases => [.. Fixtures().Select(c => c!["name"]!.GetValue<string>())];

    private static JsonArray Fixtures() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "testdata/merge-commands.json")))!["cases"]!.AsArray();

    // The cases of merge-commands.spec.ts. The phone knows only its unsent commands.
    [Theory]
    [MemberData(nameof(Cases))]
    public void Gives_the_result_of_the_survey_page(string name)
    {
        var c = Fixtures().Single(c => c!["name"]!.GetValue<string>() == name)!;
        var through = c["storedThrough"]!.GetValue<int>();
        var unsent = StoredCommand.ListFrom(c["events"]!.ToJsonString()).Where(e => e.Seq > through).ToList();
        var expected = c["expected"]!;

        var merged = CommandMerge.Merge(unsent, through, StoredCommand.ListFrom(c["incoming"]!.ToJsonString()));

        Assert.Equal(expected["storedThrough"]!.GetValue<int>(), merged.StoredThrough);
        Assert.Equal(expected["seqs"]!.ToJsonString(), JsonSerializer.Serialize(merged.Seqs.Select(p => new[] { p.Key, p.Value })));
        Assert.True(JsonNode.DeepEquals(expected["pending"], new JsonArray([.. merged.Pending.Select(p => p.ToJson())])));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[1]")]
    [InlineData("[{\"seq\":\"x\",\"at\":\"\",\"command\":\"\"}]")]
    [InlineData("nonsense")]
    public void Refuses_what_is_no_list_of_commands(string json) =>
        Assert.Throws<FormatException>(() => StoredCommand.ListFrom(json));
}

// Forms as the API keeps them: a command per seq, the same one again is fine, another one is a conflict.
public sealed class FakeForms
{
    private readonly Lock _gate = new();
    public Dictionary<Guid, List<StoredCommand>> Logs { get; } = [];
    public HashSet<Guid> Submitted { get; } = [];
    public HashSet<Guid> Gone { get; } = [];
    public List<string> Submits { get; } = [];
    // Commands of this phone, by key. The API knows them by the visitor cookie.
    private readonly HashSet<string> _mine = [];
    // Stores the submit, then loses the response.
    public int LoseSubmits { get; set; }
    public bool Offline { get; set; }
    // Stores the batch, then loses the response.
    public int LoseResponses { get; set; }
    public HttpResponseMessage? Refuse { get; set; }
    public List<int> Batches { get; } = [];
    public Action? OnAppend { get; set; }

    public HttpResponseMessage Answer(HttpRequestMessage request)
    {
        if (request.Method == HttpMethod.Post && !Offline) OnAppend?.Invoke();
        lock (_gate)
        {
            if (Offline) throw new HttpRequestException("offline");
            var parts = request.RequestUri!.AbsolutePath.Split('/');
            var token = Guid.Parse(parts[6]);
            if (Gone.Contains(token)) return FakeHandler.Json("{\"detail\":\"Form not found.\"}", HttpStatusCode.NotFound);
            var log = Logs.TryGetValue(token, out var found) ? found : Logs[token] = [];
            if (request.Method == HttpMethod.Get)
                return parts.Length == 7
                    ? FakeHandler.Json(Submitted.Contains(token) ? "{\"submittedAt\":\"2026-01-01T00:00:00Z\"}" : "{\"submittedAt\":null}")
                    : FakeHandler.Json(new JsonArray([.. log.Where(c => c.Seq > After(request) && (!Submitted.Contains(token) || c.Command == "CompleteForm")).Select(Listed)]).ToJsonString());
            if (request.Method == HttpMethod.Patch)
            {
                if (!Submitted.Add(token)) return FakeHandler.Json("{\"detail\":\"This form was already submitted.\"}", HttpStatusCode.Conflict);
                Submits.Add(request.Content!.ReadAsStringAsync().Result);
                return LoseSubmits-- > 0 ? throw new HttpRequestException("connection lost") : FakeHandler.Json("{}");
            }
            if (Refuse is not null) return Refuse;
            var sent = StoredCommand.ListFrom(JsonNode.Parse(request.Content!.ReadAsStringAsync().Result)!["commands"]!.ToJsonString());
            Batches.Add(sent.Count);
            if (Submitted.Contains(token) || sent.Any(s => log.Any(c => c.Seq == s.Seq && c.Key != s.Key)))
                return FakeHandler.Json("{\"detail\":\"conflict\"}", HttpStatusCode.Conflict);
            log.AddRange(sent.Where(s => log.All(c => c.Seq != s.Seq)));
            _mine.UnionWith(sent.Select(c => c.Key));
            log.Sort((a, b) => a.Seq - b.Seq);
            return LoseResponses-- > 0 ? throw new HttpRequestException("connection lost") : new(HttpStatusCode.NoContent);
        }
    }

    private JsonObject Listed(StoredCommand c)
    {
        var json = c.ToJson();
        json["mine"] = _mine.Contains(c.Key);
        return json;
    }

    private static int After(HttpRequestMessage request) =>
        request.RequestUri!.Query is { Length: > 0 } q ? int.Parse(q.Split('=')[1]) : -1;
}

// One phone: its own store, talking to the shared forms.
public sealed class FakePhone : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("offline-").FullName;
    private readonly FakeForms _forms;
    public static readonly Uri Server = new("http://10.0.2.2:4200");
    public MemoryStore Secrets { get; } = new();
    public Microsoft.Extensions.Time.Testing.FakeTimeProvider Time { get; } = new();
    public List<string> Log { get; } = [];
    public OfflineStore Store { get; private set; } = null!;
    public Outbox Outbox { get; private set; } = null!;
    public ApiConnection Api { get; private set; } = null!;
    public string File => Path.Combine(_folder, "offline.db");

    public FakePhone(FakeForms forms)
    {
        _forms = forms;
        Start();
    }

    // As after the app was killed: only the file and the secrets stay. The old store is not closed.
    public void Start()
    {
        Store = new(File, Secrets, Log.Add);
        var connections = new Connections(new CookieJar(new MemoryStore()), _ => new FakeHandler(_forms.Answer));
        var build = new BuildInfo(Server.ToString(), true);
        Api = connections.Saved(new MemorySettings(), build);
        Outbox = new(connections, new MemorySettings(), build, Store, Log.Add, Time);
    }

    public Task Save(ShareLink link, params StoredCommand[] commands) => Store.SaveAsync(Server, link, -1, commands);
    public Task<List<StoredCommand>> Unsent(ShareLink link) => Store.UnsentAsync(Server, link);

    public void Dispose()
    {
        Store.Dispose();
        Directory.Delete(_folder, true);
    }
}

public class OfflineTests
{
    private static readonly ShareLink Link = new(Guid.NewGuid(), Guid.NewGuid());
    private static int _time;

    private static StoredCommand Set(int seq, string name, JsonNode? value) =>
        new(seq, DateTimeOffset.UnixEpoch.AddMilliseconds(Interlocked.Increment(ref _time)).ToString("O"), "ChangeAnswer", new JsonObject { ["name"] = name, ["value"] = value });

    private static string Json(IEnumerable<StoredCommand> commands) => string.Join('\n', commands.Select(c => c.ToJson().ToJsonString()));

    [Fact]
    public async Task Saved_commands_are_there_after_the_app_was_killed()
    {
        using var phone = new FakePhone(new());
        var saved = new[] { Set(3, "a", "x"), Set(4, "b", new JsonArray(1, 2.5, "\u00e9")) };
        await phone.Save(Link, saved);
        phone.Start();
        Assert.Equal(Json(saved), Json(await phone.Unsent(Link)));
        Assert.Empty(await phone.Unsent(Link with { Token = Guid.NewGuid() }));
        Assert.Empty(await phone.Store.UnsentAsync(new("http://other"), Link));
    }

    [Fact]
    public async Task Forgets_what_the_server_has_and_replaces_all_after_a_merge()
    {
        using var phone = new FakePhone(new());
        await phone.Save(Link, Set(0, "a", 1), Set(1, "a", 2), Set(2, "a", 3));
        await phone.Store.SaveAsync(FakePhone.Server, Link, 1, []);
        Assert.Equal([2], (await phone.Unsent(Link)).Select(c => c.Seq));
        await phone.Store.SaveAsync(FakePhone.Server, Link, 4, [Set(5, "a", 3)], replace: true);
        Assert.Equal([5], (await phone.Unsent(Link)).Select(c => c.Seq));
    }

    [Fact]
    public async Task The_file_holds_no_answer_in_plain_text_and_opens_only_with_its_key()
    {
        using var phone = new FakePhone(new());
        await phone.Save(Link, Set(0, "a", "a very secret answer"));
        phone.Store.Dispose();
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(phone.File)!))
        {
            var text = System.Text.Encoding.Latin1.GetString(await File.ReadAllBytesAsync(file));
            Assert.DoesNotContain("secret", text);
            Assert.DoesNotContain("SQLite format", text);
        }

        // The phone lost its secrets: a new file, and the old one is kept aside.
        phone.Secrets.Values.Clear();
        phone.Start();
        Assert.Empty(await phone.Unsent(Link));
        Assert.False(phone.Store.Failed);
        Assert.True(File.Exists(phone.File + ".unreadable"));
    }

    [Fact]
    public async Task Without_a_place_to_save_it_says_so_and_goes_on()
    {
        using var store = new OfflineStore("/nowhere/at/all.db", new MemoryStore());
        await store.SaveAsync(FakePhone.Server, Link, -1, [Set(0, "a", 1)]);
        Assert.True(store.Failed);
        Assert.Empty(await store.UnsentAsync(FakePhone.Server, Link));
        Assert.Empty(await store.UnsentFormsAsync(FakePhone.Server));
    }

    [Fact]
    public async Task A_full_disk_fails_and_works_again_once_there_is_room()
    {
        using var phone = new FakePhone(new());
        await phone.Save(Link, Set(0, "a", 1));
        await phone.Store.LimitPagesAsync(20);
        await phone.Save(Link, Set(1, "photo", new string('x', 500_000)));
        Assert.True(phone.Store.Failed);
        await phone.Store.LimitPagesAsync(100_000);
        await phone.Save(Link, Set(1, "photo", new string('x', 500_000)));
        Assert.False(phone.Store.Failed);
        Assert.Equal([0, 1], (await phone.Unsent(Link)).Select(c => c.Seq));
    }

    [Fact]
    public async Task Sends_what_waited_once_the_server_answers()
    {
        var forms = new FakeForms { Offline = true };
        using var phone = new FakePhone(forms);
        var other = Link with { Token = Guid.NewGuid() };
        await phone.Save(Link, Set(0, "a", 1));
        await phone.Save(other, [.. Enumerable.Range(0, 1100).Select(i => Set(i, "b", i))]);
        await phone.Outbox.RunAsync();
        Assert.Empty(forms.Logs);
        Assert.Equal(2, (await phone.Store.UnsentFormsAsync(FakePhone.Server)).Count);

        forms.Offline = false;
        await phone.Outbox.RunAsync();
        Assert.Empty(await phone.Store.UnsentFormsAsync(FakePhone.Server));
        Assert.Single(forms.Logs[Link.Token]);
        Assert.Equal(1100, forms.Logs[other.Token].Count);
        Assert.Equal([1, 500, 500, 100], forms.Batches);
    }

    [Fact]
    public async Task Tries_again_by_itself_less_and_less_often()
    {
        var forms = new FakeForms { Offline = true };
        using var phone = new FakePhone(forms);
        await phone.Save(Link, Set(0, "a", 1));
        await phone.Outbox.RunAsync();
        Assert.Single(phone.Log);
        foreach (var (seconds, runs) in new[] { (1, 1), (1, 2), (3, 2), (1, 3) })
        {
            phone.Time.Advance(TimeSpan.FromSeconds(seconds));
            for (var i = 0; i < 100 && phone.Log.Count < runs; i++) await Task.Delay(10);
            await Task.Delay(30);
            Assert.Equal(runs, phone.Log.Count);
        }
        forms.Offline = false;
        phone.Time.Advance(TimeSpan.FromSeconds(8));
        for (var i = 0; i < 100 && (await phone.Unsent(Link)).Count > 0; i++) await Task.Delay(10);
        Assert.Single(forms.Logs[Link.Token]);
    }

    [Fact]
    public async Task A_large_answer_goes_alone()
    {
        var forms = new FakeForms();
        using var phone = new FakePhone(forms);
        await phone.Save(Link, Set(0, "a", 1), Set(1, "p", new string('x', 6_000_000)), Set(2, "q", new string('y', 6_000_000)), Set(3, "b", 1));
        await phone.Outbox.RunAsync();
        Assert.Equal([2, 2], forms.Batches);
    }

    [Fact]
    public async Task A_lost_response_stores_nothing_twice()
    {
        var forms = new FakeForms { LoseResponses = 1 };
        using var phone = new FakePhone(forms);
        await phone.Save(Link, Set(0, "a", 1), Set(1, "a", 2));
        await phone.Outbox.RunAsync();
        Assert.Equal(2, (await phone.Unsent(Link)).Count);
        await phone.Save(Link, Set(2, "a", 3));
        await phone.Outbox.RunAsync();
        Assert.Equal([0, 1, 2], forms.Logs[Link.Token].Select(c => c.Seq));
        Assert.Empty(await phone.Unsent(Link));
    }

    [Fact]
    public async Task Keeps_what_the_server_refuses_with_the_reason()
    {
        var forms = new FakeForms();
        using var phone = new FakePhone(forms);
        async Task<string?> Problem()
        {
            phone.Start();
            await phone.Outbox.RunAsync();
            var form = Assert.Single(await phone.Store.UnsentFormsAsync(FakePhone.Server));
            Assert.Equal((Link, 1), (form.Link, form.Count));
            return form.Problem;
        }
        await phone.Save(Link, Set(0, "a", 1));

        forms.Submitted.Add(Link.Token);
        Assert.Equal(Outbox.AlreadySubmitted, await Problem());
        forms.Submitted.Clear();
        forms.Gone.Add(Link.Token);
        Assert.Equal(Outbox.NotFound, await Problem());
        forms.Gone.Clear();
        forms.Refuse = FakeHandler.Json("{\"detail\":\"A form stores at most 5000 commands.\"}", HttpStatusCode.BadRequest);
        Assert.Equal("A form stores at most 5000 commands.", await Problem());
        forms.Refuse = new(HttpStatusCode.RequestEntityTooLarge) { Content = new StringContent("<html>") };
        Assert.Equal("The server answered 413.", await Problem());

        // Not again and again: the answers can be megabytes.
        forms.Refuse = null;
        var sent = forms.Batches.Count;
        await phone.Outbox.RunAsync();
        Assert.Equal(sent, forms.Batches.Count);

        // It may work once the form was opened again, or after signing in.
        await phone.Outbox.HoldAsync(Link);
        phone.Outbox.Release(Link);
        await phone.Outbox.RunAsync();
        Assert.Empty(await phone.Store.UnsentFormsAsync(FakePhone.Server));
    }

    [Fact]
    public async Task A_refused_form_does_not_hold_up_the_others()
    {
        var forms = new FakeForms();
        using var phone = new FakePhone(forms);
        var other = Link with { Token = Guid.NewGuid() };
        await phone.Save(Link, Set(0, "photo", "old"));
        forms.Gone.Add(Link.Token);
        await phone.Outbox.RunAsync();
        await phone.Save(other, Set(0, "a", 1));
        Assert.Equal([other, Link], (await phone.Store.UnsentFormsAsync(FakePhone.Server)).Select(f => f.Link));
        await phone.Outbox.RunAsync();
        Assert.Single(forms.Logs[other.Token]);
    }

    [Fact]
    public async Task Leaves_a_held_form_alone_and_stops_a_send_that_runs()
    {
        var forms = new FakeForms();
        using var phone = new FakePhone(forms);
        await phone.Save(Link, Set(0, "a", 1));
        await phone.Outbox.HoldAsync(Link);
        await phone.Outbox.RunAsync();
        Assert.Empty(forms.Batches);
        phone.Outbox.Release(Link);

        Task? hold = null;
        forms.OnAppend = () => hold ??= phone.Outbox.HoldAsync(Link);
        await phone.Outbox.RunAsync();
        await hold!.WaitAsync(TimeSpan.FromSeconds(5));
        var sent = forms.Batches.Count;
        await phone.Outbox.RunAsync();
        Assert.Equal(sent, forms.Batches.Count);
    }

    // Phones that share forms, go offline, get killed and lose responses at random.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Many_phones_lose_no_answer_and_store_none_twice(int seed)
    {
        var random = new Random(seed);
        var forms = new FakeForms();
        var phones = Enumerable.Range(0, 3).Select(_ => new FakePhone(forms)).ToList();
        var made = new List<string>();
        var known = phones.ToDictionary(p => p, _ => -1);
        for (var step = 0; step < 120; step++)
        {
            var phone = phones[random.Next(phones.Count)];
            forms.Offline = random.Next(3) == 0;
            forms.LoseResponses = random.Next(4) == 0 ? 1 : 0;
            if (random.Next(5) == 0) phone.Start();
            if (random.Next(3) > 0)
            {
                // What the page does: number on from the newest command it knows.
                var unsent = await phone.Unsent(Link);
                var next = (unsent.Count > 0 ? unsent[^1].Seq : known[phone]) + 1;
                var command = Set(next, "q" + random.Next(4), step);
                made.Add(command.Key);
                await phone.Save(Link, command);
            }
            else
            {
                await phone.Outbox.RunAsync();
                if ((await phone.Unsent(Link)).Count == 0) known[phone] = forms.Logs.GetValueOrDefault(Link.Token)?.Count - 1 ?? -1;
            }
        }
        (forms.Offline, forms.LoseResponses) = (false, 0);
        foreach (var phone in phones) await phone.Outbox.RunAsync();

        var log = forms.Logs[Link.Token];
        Assert.Equal(Enumerable.Range(0, log.Count), log.Select(c => c.Seq));
        Assert.Equal(made.Order(), log.Select(c => c.Key).Order());
        foreach (var phone in phones)
        {
            Assert.Empty(await phone.Unsent(Link));
            phone.Dispose();
        }
    }
}

public class SavingBridgeTests
{
    private static readonly ShareLink Link = new(Guid.NewGuid(), Guid.NewGuid());
    private static readonly string Form = $"/api/tenants/{Link.Tenant}/forms/by-token/{Link.Token}";

    private static object Unsent(int n, int seq, int through = -1, bool replace = false, ShareLink? link = null) => new
    {
        type = "unsent", n, link = link ?? Link, through, replace,
        commands = new[] { new { seq, at = $"2026-01-01T00:00:{seq:00}.000Z", command = "ChangeAnswer", payload = new { name = "a", value = seq } } },
    };

    private static (SurveyBridge Bridge, List<JsonElement> Sent, Func<object, Task> Page) Open(FakePhone phone)
    {
        var sent = new List<JsonElement>();
        var bridge = new SurveyBridge(phone.Api, Link, m => { lock (sent) sent.Add(JsonDocument.Parse(m).RootElement); }, phone.Log.Add, outbox: phone.Outbox)
        { CloseTimeout = TimeSpan.FromMilliseconds(200) };
        return (bridge, sent, m => bridge.HandleAsync(JsonSerializer.Serialize(m, JsonSerializerOptions.Web)));
    }

    [Fact]
    public async Task Saves_in_the_order_of_the_page_even_when_messages_overtake_each_other()
    {
        using var phone = new FakePhone(new() { Offline = true });
        var (bridge, sent, page) = Open(phone);
        await page(new { type = "hello" });
        await page(new { type = "unsent-load", n = 4, link = Link });
        await page(Unsent(3, 7, through: 5, replace: true));
        await page(Unsent(2, 1));
        Assert.DoesNotContain(sent, m => m.GetProperty("type").GetString() == "unsent");
        await page(Unsent(1, 0));

        await Wait(() => { lock (sent) return sent.Any(m => m.GetProperty("type").GetString() == "unsent"); });
        var answer = sent.Single(m => m.GetProperty("type").GetString() == "unsent");
        Assert.Equal(4, answer.GetProperty("n").GetInt32());
        Assert.Equal([7], answer.GetProperty("commands").EnumerateArray().Select(c => c.GetProperty("seq").GetInt32()));
        bridge.Dispose();
    }

    [Fact]
    public async Task What_the_page_could_not_send_goes_out_after_the_close()
    {
        var forms = new FakeForms { Offline = true };
        using var phone = new FakePhone(forms);
        var (bridge, _, page) = Open(phone);
        await page(Unsent(1, 0));
        await phone.Outbox.RunAsync();
        var close = bridge.CloseAsync();
        // The last event comes after "closed", and its beacon is not sent beside the outbox.
        await page(new { type = "closed", beacons = 1, saves = 2 });
        await page(new { type = "beacon", url = Form + "/commands", body = "{\"commands\":[]}" });
        Assert.False(close.IsCompleted);
        forms.Offline = false;
        await page(Unsent(2, 1));
        await close;
        await phone.Outbox.RunAsync();
        Assert.Equal([0, 1], forms.Logs[Link.Token].Select(c => c.Seq));
        Assert.Equal([2], forms.Batches);
    }

    [Fact]
    public async Task Last_events_that_come_after_the_close_gave_up_still_go_out()
    {
        var forms = new FakeForms();
        using var phone = new FakePhone(forms);
        var (bridge, _, page) = Open(phone);
        await bridge.CloseAsync();
        await phone.Outbox.RunAsync();
        await page(Unsent(1, 0));
        await page(new { type = "beacon", url = Form + "/commands", body = "{\"commands\":[]}" });
        await Wait(() => forms.Batches.Count == 1);
        Assert.Single(forms.Logs[Link.Token]);
    }

    [Fact]
    public async Task A_message_that_never_came_does_not_hold_back_the_later_ones()
    {
        using var phone = new FakePhone(new() { Offline = true });
        var (bridge, _, page) = Open(phone);
        await page(Unsent(1, 0));
        await page(Unsent(3, 2));
        await bridge.CloseAsync();
        Assert.Equal([0, 2], (await phone.Unsent(Link)).Select(c => c.Seq));
    }

    [Fact]
    public async Task A_submit_leaves_nothing_to_send()
    {
        using var phone = new FakePhone(new());
        var (bridge, _, page) = Open(phone);
        await page(Unsent(1, 0));
        await page(new { type = "http", id = 1, method = "PATCH", url = Form + "/submit", body = "{}" });
        await page(Unsent(2, 1));
        await bridge.CloseAsync();
        Assert.Empty(await phone.Unsent(Link));
    }

    [Fact]
    public async Task Another_form_or_a_broken_message_saves_nothing_and_blocks_nothing()
    {
        using var phone = new FakePhone(new() { Offline = true });
        var (bridge, _, page) = Open(phone);
        var other = Link with { Token = Guid.NewGuid() };
        await page(Unsent(1, 0, link: other));
        await page(new { type = "unsent", n = 2, link = Link, through = -1, replace = false, commands = "x" });
        await page(Unsent(3, 3));
        await bridge.CloseAsync();
        Assert.Empty(await phone.Unsent(other));
        Assert.Equal([3], (await phone.Unsent(Link)).Select(c => c.Seq));
    }

    [Fact]
    public async Task The_next_form_of_a_battery_frees_the_one_before()
    {
        var forms = new FakeForms();
        using var phone = new FakePhone(forms);
        var (bridge, _, page) = Open(phone);
        var next = Link with { Token = Guid.NewGuid() };
        bridge.Open(next);
        await phone.Save(Link, StoredCommand.ListFrom("""[{"seq":0,"at":"2026-01-01T00:00:00Z","command":"OpenForm","payload":{}}]""")[0]);
        await page(Unsent(1, 0, link: next));
        await phone.Outbox.RunAsync();
        Assert.True(forms.Logs.ContainsKey(Link.Token));
        Assert.Equal([1], forms.Batches);
        bridge.Dispose();
    }

    private static async Task Wait(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }
}
