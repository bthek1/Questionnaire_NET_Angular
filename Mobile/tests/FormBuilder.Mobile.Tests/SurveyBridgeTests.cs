using System.Net;
using System.Text;
using System.Text.Json;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Bridge;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Tests;

public class SurveyBridgeTests
{
    private static readonly ShareLink Link = new(Guid.Parse("11111111-1111-1111-1111-111111111111"), Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly string Form = $"/api/tenants/{Link.Tenant}/forms/by-token/{Link.Token}";

    private sealed class Harness : IDisposable
    {
        public List<JsonElement> Sent { get; } = [];
        public List<string> Log { get; } = [];
        public List<(string Method, string Path, string? Body)> Requests { get; } = [];
        public SurveyBridge Bridge { get; }

        public Harness(Func<HttpRequestMessage, HttpResponseMessage>? answer = null, ShareLink? link = null)
        {
            var handler = new FakeHandler(r =>
            {
                lock (Requests) Requests.Add((r.Method.Method, r.RequestUri!.PathAndQuery, r.Content?.ReadAsStringAsync().Result));
                return (answer ?? (_ => FakeHandler.Json("{\"ok\":true}")))(r);
            });
            var api = new ApiConnection(ServerAddress.Parse("http://10.0.2.2:4200", true), new CookieJar(new MemoryStore()), _ => handler);
            Bridge = new SurveyBridge(api, link ?? Link, m => { lock (Sent) Sent.Add(JsonDocument.Parse(m).RootElement); }, Log.Add);
        }

        // Early requests can still be on their way.
        public int Count(string path)
        {
            lock (Requests) return Requests.Count(r => r.Path == path);
        }

        public string[] SentTypes => [.. Sent.Select(m => m.GetProperty("type").GetString()!)];

        public Task Page(object message) => Bridge.HandleAsync(JsonSerializer.Serialize(message));

        public void Dispose() => Bridge.Dispose();
    }

    [Fact]
    public async Task Hello_names_the_form_to_open()
    {
        using var h = new Harness();
        await h.Page(new { type = "hello" });
        var link = h.Sent.Single().GetProperty("link");
        Assert.Equal("open", h.Sent[0].GetProperty("type").GetString());
        Assert.Equal((Link.Tenant.ToString(), Link.Token.ToString()), (link.GetProperty("tenant").GetString(), link.GetProperty("token").GetString()));
    }

    [Fact]
    public async Task What_the_page_asks_first_is_fetched_once_before_it_asks()
    {
        using var h = new Harness(r => FakeHandler.Json($"{{\"path\":\"{r.RequestUri!.AbsolutePath[Form.Length..]}\"}}"));
        h.Bridge.Prefetch();
        string[] rests = ["", "/prior-answers", "/commands"];
        foreach (var rest in rests) await h.Page(new { type = "http", id = 1, method = "GET", url = Form + rest });
        Assert.Equal(rests, h.Sent.Select(m => JsonDocument.Parse(m.GetProperty("body").GetString()!).RootElement.GetProperty("path").GetString()!));
        Assert.Equal(3, h.Requests.Count);

        // A later request gets the state of its own moment.
        await h.Page(new { type = "http", id = 2, method = "GET", url = Form });
        Assert.Equal(4, h.Requests.Count);
    }

    [Fact]
    public async Task An_early_request_that_failed_is_sent_again_when_the_page_asks()
    {
        var asked = new HashSet<string>();
        using var h = new Harness(r =>
        {
            lock (asked) return asked.Add(r.RequestUri!.AbsolutePath) ? throw new HttpRequestException("offline") : FakeHandler.Json("{\"ok\":true}");
        });
        h.Bridge.Prefetch();
        await h.Page(new { type = "http", id = 1, method = "GET", url = Form + "/commands" });
        Assert.Equal(200, h.Sent.Single().GetProperty("status").GetInt32());
        Assert.Equal(2, h.Requests.Count(r => r.Path == Form + "/commands"));
    }

    [Fact]
    public async Task The_next_form_of_a_battery_and_signing_in_fetch_again()
    {
        var next = Link with { Token = Guid.Parse("33333333-3333-3333-3333-333333333333") };
        using var h = new Harness();
        h.Bridge.Prefetch();
        h.Bridge.Open(next);
        var path = $"/api/tenants/{next.Tenant}/forms/by-token/{next.Token}";
        await h.Page(new { type = "http", id = 1, method = "GET", url = path });
        Assert.Equal(1, h.Count(path));
        h.Bridge.SignedIn();
        await h.Page(new { type = "http", id = 2, method = "GET", url = path });
        Assert.Equal(2, h.Count(path));
    }

    [Fact]
    public async Task Without_a_form_hello_opens_the_sample_and_nothing_passes()
    {
        var handler = new FakeHandler(_ => FakeHandler.Json("{}"));
        var api = new ApiConnection(ServerAddress.Parse("http://10.0.2.2:4200", true), new CookieJar(new MemoryStore()), _ => handler);
        var sent = new List<string>();
        using var bridge = new SurveyBridge(api, null, sent.Add);
        await bridge.HandleAsync("""{"type":"hello"}""");
        await bridge.HandleAsync($$"""{"type":"http","id":1,"method":"GET","url":"{{Form}}"}""");
        Assert.Equal("""{"type":"open","link":null,"slot":false,"signedIn":false,"state":null}""", sent[0]);
        Assert.Contains("\"status\":403", sent[1]);
        Assert.Empty(handler.Paths);
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("GET", "/prior-answers")]
    [InlineData("GET", "/commands?after=4")]
    [InlineData("POST", "/commands")]
    [InlineData("PATCH", "/submit")]
    public async Task Passes_the_share_token_endpoints_of_its_form(string method, string rest)
    {
        using var h = new Harness();
        await h.Page(new { type = "http", id = 7, method, url = Form + rest, body = method == "GET" ? null : "{\"a\":1}" });

        var (m, path, body) = Assert.Single(h.Requests);
        Assert.Equal((method, Form + rest, method == "GET" ? null : "{\"a\":1}"), (m, path, body));
        var answer = h.Sent.Single();
        Assert.Equal((7, 200, "{\"ok\":true}"), (answer.GetProperty("id").GetInt32(), answer.GetProperty("status").GetInt32(), answer.GetProperty("body").GetString()));
    }

    [Theory]
    [InlineData("GET", "/api/forms")]
    [InlineData("GET", "/api/auth/manage/info")]
    [InlineData("DELETE", "{form}")]
    [InlineData("PATCH", "{form}")]
    [InlineData("GET", "/api/tenants/{tenant}/forms/by-token/33333333-3333-3333-3333-333333333333")]
    [InlineData("GET", "{form}/../../../../forms")]
    [InlineData("GET", "https://evil.example.com{form}")]
    [InlineData("GET", "{form}/commands/stream")]
    public async Task Refuses_everything_else_and_logs_it(string method, string url)
    {
        using var h = new Harness();
        url = url.Replace("{form}", Form).Replace("{tenant}", Link.Tenant.ToString());
        await h.Page(new { type = "http", id = 3, method, url });

        Assert.Empty(h.Requests);
        Assert.Equal(403, h.Sent.Single().GetProperty("status").GetInt32());
        Assert.Equal($"Bridge refused {method} {url}", Assert.Single(h.Log));
    }

    [Fact]
    public async Task Passes_an_error_answer_on_and_reports_an_unreachable_server_as_0()
    {
        using var h = new Harness(r => r.Method == HttpMethod.Get
            ? FakeHandler.Json("""{"detail":"Not found."}""", HttpStatusCode.NotFound)
            : throw new HttpRequestException("Connection refused"));
        await h.Page(new { type = "http", id = 1, method = "GET", url = Form });
        await h.Page(new { type = "http", id = 2, method = "POST", url = Form + "/commands", body = "{}" });

        Assert.Equal((404, """{"detail":"Not found."}"""), (h.Sent[0].GetProperty("status").GetInt32(), h.Sent[0].GetProperty("body").GetString()));
        Assert.Equal((0, "Connection refused"), (h.Sent[1].GetProperty("status").GetInt32(), h.Sent[1].GetProperty("body").GetString()));
    }

    [Fact]
    public async Task A_request_that_hangs_ends_as_0()
    {
        var before = SurveyBridge.RequestTimeout;
        SurveyBridge.RequestTimeout = TimeSpan.FromMilliseconds(50);
        try
        {
            var handler = new HangingHandler();
            var api = new ApiConnection(ServerAddress.Parse("http://10.0.2.2:4200", true), new CookieJar(new MemoryStore()), _ => handler);
            var sent = new List<string>();
            using var bridge = new SurveyBridge(api, Link, sent.Add);
            await bridge.HandleAsync($$"""{"type":"http","id":1,"method":"GET","url":"{{Form}}"}""");
            Assert.Contains("\"status\":0", Assert.Single(sent));
        }
        finally
        {
            SurveyBridge.RequestTimeout = before;
        }
    }

    [Fact]
    public async Task Beacons_only_the_commands_of_its_form()
    {
        using var h = new Harness();
        await h.Page(new { type = "beacon", url = Form + "/commands", body = "{\"commands\":[]}" });
        await h.Page(new { type = "beacon", url = Form + "/submit", body = "{}" });

        Assert.Equal(("POST", Form + "/commands", "{\"commands\":[]}"), Assert.Single(h.Requests));
        Assert.Empty(h.Sent);
        Assert.Equal($"Bridge refused beacon {Form}/submit", Assert.Single(h.Log));
    }

    [Fact]
    public async Task Puts_a_message_that_came_in_parts_together_in_any_order()
    {
        using var h = new Harness();
        var text = JsonSerializer.Serialize(new { type = "http", id = 9, method = "POST", url = Form + "/commands", body = "{\"commands\":[]}" });
        object Part(int index) => new { type = "part", id = 1, index, count = 3, text = text[(index * 40)..(index == 2 ? text.Length : (index + 1) * 40)] };
        await h.Page(Part(2));
        await h.Page(Part(0));
        Assert.Empty(h.Requests);
        await h.Page(Part(1));

        Assert.Equal(("POST", Form + "/commands", "{\"commands\":[]}"), Assert.Single(h.Requests));
        Assert.Equal(9, Assert.Single(h.Sent).GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Streams_the_signals_of_its_form_and_says_when_the_stream_ends()
    {
        using var h = new Harness(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("event: changed\ndata: {\"seq\":3,\"submitted\":false}\n\nevent: changed\ndata: {\"seq\":4,\"submitted\":true}\n\n", Encoding.UTF8, "text/event-stream"),
        });
        await h.Page(new { type = "stream-open", id = 5, url = Form + "/commands/stream" });
        await WaitFor(() => h.Sent.Count == 3);

        Assert.Equal(Form + "/commands/stream", Assert.Single(h.Requests).Path);
        Assert.Equal(["signal 3 False", "signal 4 True", "stream-closed"], h.Sent.Select(m => m.GetProperty("type").GetString() switch
        {
            "signal" => $"signal {m.GetProperty("seq").GetInt32()} {m.GetProperty("submitted").GetBoolean()}",
            var t => t,
        }));
        Assert.All(h.Sent, m => Assert.Equal(5, m.GetProperty("id").GetInt32()));
    }

    [Fact]
    public async Task Refuses_another_stream_at_once()
    {
        using var h = new Harness();
        await h.Page(new { type = "stream-open", id = 2, url = "/api/tenants/x/forms/by-token/y/commands/stream" });
        Assert.Equal("stream-closed", h.Sent.Single().GetProperty("type").GetString());
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task A_closed_stream_sends_nothing_more()
    {
        var handler = new HangingHandler();
        var api = new ApiConnection(ServerAddress.Parse("http://10.0.2.2:4200", true), new CookieJar(new MemoryStore()), _ => handler);
        var sent = new List<string>();
        using var bridge = new SurveyBridge(api, Link, sent.Add);
        await bridge.HandleAsync($$"""{"type":"stream-open","id":1,"url":"{{Form}}/commands/stream"}""");
        await WaitFor(() => handler.Started);
        await bridge.HandleAsync("""{"type":"stream-close","id":1}""");
        await WaitFor(() => handler.Cancelled);
        await Task.Delay(50);
        Assert.Empty(sent);
    }

    [Fact]
    public async Task Opens_the_next_form_of_a_battery_and_then_passes_only_that_one()
    {
        using var h = new Harness();
        var next = new ShareLink(Link.Tenant, Guid.NewGuid());
        h.Bridge.Open(next);
        Assert.Equal(next.Token.ToString(), h.Sent.Single().GetProperty("link").GetProperty("token").GetString());

        await h.Page(new { type = "http", id = 1, method = "GET", url = Form });
        await h.Page(new { type = "http", id = 2, method = "GET", url = Form.Replace(Link.Token.ToString(), next.Token.ToString()) });
        Assert.Equal([403, 200], h.Sent.Skip(1).Select(m => m.GetProperty("status").GetInt32()));
    }

    [Fact]
    public async Task Tells_the_page_once_when_it_is_hidden_and_shown()
    {
        using var h = new Harness();
        h.Bridge.SetVisible(true);
        h.Bridge.SetVisible(false);
        h.Bridge.SetVisible(false);
        h.Bridge.SetVisible(true);
        Assert.Equal(["hide", "show"], h.SentTypes);
        await h.Page(new { type = "hello" });
        Assert.Equal(["hide", "show", "open"], h.SentTypes);
    }

    [Fact]
    public async Task A_page_that_loads_in_the_background_learns_that_it_is_hidden()
    {
        using var h = new Harness();
        h.Bridge.SetVisible(false);
        await h.Page(new { type = "hello" });
        Assert.Equal(["hide", "open", "hide"], h.SentTypes);
    }

    [Fact]
    public async Task Close_waits_for_every_beacon_also_one_that_comes_after_closed()
    {
        using var h = new Harness();
        var close = h.Bridge.CloseAsync();
        Assert.Equal(["close"], h.SentTypes);
        var beacon = new { type = "beacon", url = Form + "/commands", body = "{}" };
        await h.Page(beacon);
        await h.Page(new { type = "closed", beacons = 2 });
        await Task.Delay(50);
        Assert.False(close.IsCompleted);

        await h.Page(beacon);
        await close.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(2, h.Requests.Count);
        Assert.Empty(h.Log);
    }

    [Fact]
    public async Task Close_gives_up_on_a_page_that_does_not_answer_and_ends_its_stream()
    {
        var handler = new HangingHandler();
        var api = new ApiConnection(ServerAddress.Parse("http://10.0.2.2:4200", true), new CookieJar(new MemoryStore()), _ => handler);
        var log = new List<string>();
        using var bridge = new SurveyBridge(api, Link, _ => { }, log.Add) { CloseTimeout = TimeSpan.FromMilliseconds(50) };
        await bridge.HandleAsync($$"""{"type":"stream-open","id":1,"url":"{{Form}}/commands/stream"}""");
        await WaitFor(() => handler.Started);
        await bridge.CloseAsync();
        await WaitFor(() => handler.Cancelled);
        Assert.Equal("Bridge: the page did not answer close", Assert.Single(log));
    }

    [Fact]
    public async Task Passes_the_pages_own_messages_to_the_app_and_ignores_garbage()
    {
        using var h = new Harness();
        var seen = new List<string>();
        h.Bridge.PageMessage += seen.Add;
        await h.Page(new { type = "submitted" });
        await h.Bridge.HandleAsync("not json");
        Assert.Equal(["submitted"], seen);
        Assert.StartsWith("Bridge: unreadable message not json", Assert.Single(h.Log));
    }

    private static async Task WaitFor(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        public volatile bool Started;
        public volatile bool Cancelled;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Started = true;
            try
            {
                await Task.Delay(Timeout.Infinite, cancel);
            }
            finally
            {
                Cancelled = true;
            }
            throw new System.Diagnostics.UnreachableException();
        }
    }
}
