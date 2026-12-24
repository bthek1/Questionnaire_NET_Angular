using System.Collections.Concurrent;
using System.Net;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Session;
using Microsoft.Extensions.Time.Testing;

namespace FormBuilder.Mobile.Tests;

// The auth side and one form endpoint, with cookies that the test looks at by itself.
internal sealed class FakeServer : HttpMessageHandler
{
    public static readonly Uri Origin = new("https://forms.example.com");
    public const string Expired = """{"type":"/problems/session-expired","detail":"Your session has expired."}""";
    public const string SettingUp = """{"type":"/problems/setting-up","detail":"Your organisation is being set up. Try again in a moment."}""";

    public ConcurrentQueue<(string Call, string Body)> Requests { get; } = [];
    public int Count(string call) => Requests.Count(r => r.Call == call);

    // Null: the token request answers 401.
    public string? Email { get; set; } = "a@example.com";
    public Guid UserId { get; set; } = Guid.NewGuid();
    public Func<Task<HttpResponseMessage>>? Token { get; set; }
    public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => new(HttpStatusCode.OK);
    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero));
    public MemoryStore Store { get; }
    public CookieJar Jar { get; }
    public Connections Connections { get; }
    public MemorySettings Settings { get; } = new();
    public BuildInfo Build { get; } = new(Origin.ToString(), AllowPlainHttp: false);

    public FakeServer(bool signedIn = true, MemoryStore? store = null)
    {
        Store = store ?? new MemoryStore();
        Jar = new CookieJar(Store);
        if (signedIn) Jar.Container.Add(new Cookie("session", "s", "/api/auth", Origin.Host));
        Connections = new Connections(Jar, _ => this, Time);
    }

    public UserSession Session => Connections.Session;
    public HttpClient Http => Connections.Saved(Settings, Build).Http;

    public async Task<FakeServer> LoadedAsync()
    {
        Connections.Saved(Settings, Build);
        await Session.LoadAsync();
        return this;
    }

    public HttpResponseMessage TokenAnswer() => Email is null
        ? new(HttpStatusCode.Unauthorized)
        : FakeHandler.Json($$"""{"user":{"id":"{{UserId}}","email":"{{Email}}","tenantId":"{{Guid.Empty}}","tenantName":"Org"},"expiresAt":"{{Time.GetUtcNow().AddMinutes(5):O}}"}""");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancel);
        var call = $"{request.Method} {request.RequestUri!.PathAndQuery}";
        Requests.Enqueue((call, body));
        if (call != Calls.Token) return Answer(request);
        return Token is null ? TokenAnswer() : await Token();
    }

    public static class Calls
    {
        public const string Token = "POST /api/auth/token";
        public const string Login = "POST /api/auth/login?useCookies=true";
        public const string Logout = "POST /api/auth/logout";
    }

    public static async Task UntilAsync(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(5);
        Assert.True(done());
    }
}

public class SessionTests
{
    private const string Token = FakeServer.Calls.Token;

    private static HttpResponseMessage Unauthorized(string body = "") => FakeHandler.Json(body, HttpStatusCode.Unauthorized);

    [Fact]
    public async Task Loads_the_user_of_the_saved_cookies_once()
    {
        var server = await new FakeServer().LoadedAsync();
        await server.Session.LoadAsync();
        Assert.Equal("a@example.com", server.Session.User!.Email);
        Assert.True(server.Session.IsSignedIn);
        Assert.Equal(1, server.Count(Token));
    }

    [Fact]
    public async Task A_visitor_does_not_wait_for_a_token_request()
    {
        var server = await new FakeServer(signedIn: false).LoadedAsync();
        Assert.False(server.Session.IsSignedIn);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task An_ended_session_at_start_means_a_visitor()
    {
        var server = await new FakeServer { Email = null }.LoadedAsync();
        await server.Session.LoadAsync();
        Assert.False(server.Session.IsSignedIn);
        Assert.Equal(1, server.Count(Token));
    }

    [Fact]
    public async Task A_phone_that_started_offline_is_signed_in_once_the_server_answers()
    {
        var server = new FakeServer { Token = () => throw new HttpRequestException("offline") };
        await server.LoadedAsync();
        Assert.False(server.Session.IsSignedIn);
        server.Token = null;
        await server.Session.LoadAsync();
        Assert.True(server.Session.IsSignedIn);
    }

    [Fact]
    public async Task Ten_parallel_401s_renew_once_and_are_sent_again_with_their_bodies()
    {
        var server = await new FakeServer().LoadedAsync();
        var renewed = false;
        var refused = 0;
        var gate = new TaskCompletionSource();
        server.Token = async () => { await gate.Task; renewed = true; return server.TokenAnswer(); };
        server.Answer = _ => Volatile.Read(ref renewed) ? new(HttpStatusCode.OK) : Refuse();
        HttpResponseMessage Refuse() { Interlocked.Increment(ref refused); return Unauthorized(FakeServer.Expired); }

        var calls = Enumerable.Range(0, 10).Select(n => server.Http.PostAsync("/api/forms", new StringContent($"body {n}"))).ToList();
        await FakeServer.UntilAsync(() => refused == 10);
        await Task.Delay(50);
        gate.SetResult();
        var answers = await Task.WhenAll(calls);

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        Assert.Equal(2, server.Count(Token)); // the load and one renewal
        Assert.Equal(20, server.Count("POST /api/forms"));
        Assert.All(Enumerable.Range(0, 10), n => Assert.Equal(2, server.Requests.Count(r => r.Body == $"body {n}")));
        Assert.True(server.Session.IsSignedIn);
    }

    [Fact]
    public async Task Goes_on_as_a_visitor_when_the_session_has_ended()
    {
        var server = await new FakeServer().LoadedAsync();
        server.Email = null;
        var first = true;
        server.Answer = _ => { var refuse = first; first = false; return refuse ? Unauthorized(FakeServer.Expired) : new(HttpStatusCode.OK); };

        var answer = await server.Http.GetAsync("/api/public/forms");

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.False(server.Session.IsSignedIn);
    }

    [Fact]
    public async Task Keeps_the_session_when_the_auth_side_does_not_answer()
    {
        var server = await new FakeServer().LoadedAsync();
        server.Token = () => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
        server.Answer = _ => Unauthorized(FakeServer.Expired);

        var answer = await server.Http.GetAsync("/api/forms");

        Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
        Assert.Equal(FakeServer.Expired, await answer.Content.ReadAsStringAsync());
        Assert.True(server.Session.IsSignedIn);
        Assert.Equal(1, server.Count("GET /api/forms"));
    }

    [Fact]
    public async Task Renews_only_once_for_one_request()
    {
        var server = await new FakeServer().LoadedAsync();
        server.Answer = _ => Unauthorized(FakeServer.Expired);
        await server.Http.GetAsync("/api/forms");
        Assert.Equal(2, server.Count("GET /api/forms"));
        Assert.Equal(2, server.Count(Token));
        Assert.False(server.Session.IsSignedIn);
    }

    [Theory]
    [InlineData("/api/forms", false)]
    [InlineData("/api/auth/manage/info", false)]
    [InlineData("/api/auth/login?useCookies=true", true)]
    [InlineData("/api/auth/logout", true)]
    [InlineData("/api/auth/me", true)]
    public async Task Any_other_401_ends_the_session_except_on_a_session_call(string path, bool signedIn)
    {
        var server = await new FakeServer().LoadedAsync();
        server.Answer = _ => Unauthorized();
        await server.Http.GetAsync(path);
        Assert.Equal(signedIn, server.Session.IsSignedIn);
        Assert.Equal(1, server.Count(Token));
    }

    [Fact]
    public async Task Renews_a_minute_before_the_token_expires()
    {
        var server = await new FakeServer().LoadedAsync();
        server.Time.Advance(TimeSpan.FromSeconds(239));
        await Task.Delay(30);
        Assert.Equal(1, server.Count(Token));
        server.Time.Advance(TimeSpan.FromSeconds(1));
        await FakeServer.UntilAsync(() => server.Count(Token) == 2);
    }

    [Fact]
    public async Task Waits_while_the_app_is_in_the_background_and_renews_when_it_is_back()
    {
        var server = await new FakeServer().LoadedAsync();
        server.Session.SetVisible(false);
        server.Time.Advance(TimeSpan.FromHours(1));
        await Task.Delay(30);
        Assert.Equal(1, server.Count(Token));
        server.Session.SetVisible(true);
        await FakeServer.UntilAsync(() => server.Count(Token) == 2);
    }

    [Fact]
    public async Task Does_not_renew_a_fresh_token_or_for_a_visitor_when_the_app_is_back()
    {
        var server = await new FakeServer().LoadedAsync();
        server.Session.SetVisible(false);
        server.Session.SetVisible(true);
        var visitor = await new FakeServer(signedIn: false).LoadedAsync();
        visitor.Session.SetVisible(true);
        await Task.Delay(30);
        Assert.Equal(1, server.Count(Token));
        Assert.Empty(visitor.Requests);
    }

    [Fact]
    public async Task Tries_again_in_30_s_when_a_renewal_failed_and_stops_after_a_401()
    {
        var server = await new FakeServer().LoadedAsync();
        server.Token = () => throw new HttpRequestException("offline");
        server.Time.Advance(TimeSpan.FromMinutes(4));
        await FakeServer.UntilAsync(() => server.Count(Token) == 2);
        await Task.Delay(30);
        Assert.True(server.Session.IsSignedIn);

        server.Token = null;
        server.Email = null;
        server.Time.Advance(TimeSpan.FromSeconds(30));
        await FakeServer.UntilAsync(() => !server.Session.IsSignedIn);
        server.Time.Advance(TimeSpan.FromHours(1));
        await Task.Delay(30);
        Assert.Equal(3, server.Count(Token));
    }

    [Fact]
    public async Task Signs_in_with_the_cookie_then_gets_a_token()
    {
        var server = await new FakeServer(signedIn: false).LoadedAsync();
        var user = await server.Session.LoginAsync("a@example.com", "a long password");
        Assert.Equal(user, server.Session.User);
        Assert.Equal([FakeServer.Calls.Login, Token], server.Requests.Select(r => r.Call));
        Assert.Equal("""{"email":"a@example.com","password":"a long password"}""", server.Requests.First().Body);
    }

    [Theory]
    [InlineData("Failed", "Wrong email or password.")]
    [InlineData("LockedOut", "Too many failed attempts. Try again in 15 minutes.")]
    [InlineData("NotAllowed", "NotAllowed")]
    public async Task Says_why_a_login_failed(string detail, string message)
    {
        var server = await new FakeServer(signedIn: false).LoadedAsync();
        server.Answer = _ => Unauthorized($$"""{"detail":"{{detail}}"}""");
        var error = await Assert.ThrowsAsync<ApiError>(() => server.Session.LoginAsync("a@example.com", "x"));
        Assert.Equal(message, error.Message);
        Assert.Equal(0, server.Count(Token));
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(null)]
    public async Task Signs_out_and_clears_every_cookie_whatever_the_server_says(HttpStatusCode? status)
    {
        var server = await new FakeServer().LoadedAsync();
        server.Jar.Container.Add(new Cookie("visitor", "v", "/", FakeServer.Origin.Host));
        await server.Jar.SaveAsync();
        server.Answer = _ => status is { } s ? new(s) : throw new HttpRequestException("offline");

        await server.Session.LogoutAsync();

        Assert.False(server.Session.IsSignedIn);
        Assert.Equal(1, server.Count(FakeServer.Calls.Logout));
        Assert.Equal("", server.Jar.Container.GetCookieHeader(new Uri(FakeServer.Origin, "/api/auth/token")));
        Assert.Empty(server.Store.Values);
    }

    [Fact]
    public async Task A_renewal_that_runs_while_signing_out_does_not_sign_in_again()
    {
        var server = await new FakeServer().LoadedAsync();
        var gate = new TaskCompletionSource();
        server.Token = async () => { await gate.Task; return server.TokenAnswer(); };
        var renewal = server.Session.RenewAsync();
        var logout = server.Session.LogoutAsync();
        gate.SetResult();
        await Task.WhenAll(renewal, logout);
        Assert.False(server.Session.IsSignedIn);
        Assert.Equal(FakeServer.Calls.Logout, server.Requests.Last().Call);
    }

    [Fact]
    public async Task Another_server_has_its_own_session()
    {
        var server = await new FakeServer().LoadedAsync();
        server.Connections.Use(ServerAddress.Parse("https://other.example.com", false));
        Assert.False(server.Session.IsSignedIn);
        await server.Session.LoadAsync();
        Assert.False(server.Session.IsSignedIn);
        server.Connections.Use(ServerAddress.Parse(FakeServer.Origin.ToString(), false));
        await server.Session.LoadAsync();
        Assert.True(server.Session.IsSignedIn);
    }

    [Fact]
    public async Task Sends_a_request_again_until_the_organisation_is_ready()
    {
        var server = await new FakeServer().LoadedAsync();
        var refusals = 3;
        server.Answer = _ => refusals-- > 0 ? FakeHandler.Json(FakeServer.SettingUp, HttpStatusCode.ServiceUnavailable) : new(HttpStatusCode.OK);
        var call = server.Http.PostAsync("/api/forms", new StringContent("b"));
        await FakeServer.UntilAsync(() => server.Session.IsSettingUp);
        await RunAsync(server, call);
        Assert.Equal(HttpStatusCode.OK, (await call).StatusCode);
        Assert.Equal(4, server.Requests.Count(r => r.Body == "b"));
        Assert.False(server.Session.IsSettingUp);
    }

    [Fact]
    public async Task Gives_up_on_a_setup_after_30_s_with_the_answer_of_the_server()
    {
        var server = await new FakeServer().LoadedAsync();
        server.Answer = _ => FakeHandler.Json(FakeServer.SettingUp, HttpStatusCode.ServiceUnavailable);
        var start = server.Time.GetUtcNow();
        var call = server.Http.GetAsync("/api/forms");
        await RunAsync(server, call);
        Assert.Equal(FakeServer.SettingUp, await (await call).Content.ReadAsStringAsync());
        Assert.Equal(31, server.Count("GET /api/forms"));
        Assert.True(server.Time.GetUtcNow() - start >= TimeSpan.FromSeconds(30));
        Assert.False(server.Session.IsSettingUp);
    }

    [Fact]
    public async Task Does_not_repeat_any_other_503()
    {
        var server = await new FakeServer().LoadedAsync();
        server.Answer = _ => new(HttpStatusCode.ServiceUnavailable);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await server.Http.GetAsync("/api/forms")).StatusCode);
        Assert.Equal(1, server.Count("GET /api/forms"));
    }

    [Theory]
    [InlineData("""{"detail":"Too late."}""", "Too late.")]
    [InlineData("""{"errors":{"Email":[],"Password":["Too short."]}}""", "Too short.")]
    [InlineData("<html>", "The server answered 400.")]
    public async Task An_error_has_the_text_of_the_server(string body, string message)
    {
        var server = await new FakeServer(signedIn: false).LoadedAsync();
        server.Answer = _ => FakeHandler.Json(body, HttpStatusCode.BadRequest);
        var error = await Assert.ThrowsAsync<ApiError>(() => server.Session.LoginAsync("a@example.com", "x"));
        Assert.Equal((message, 400), (error.Message, error.Status));
        Assert.Equal(message, ApiError.Describe(error));
        Assert.Equal("Could not reach the server.", ApiError.Describe(new HttpRequestException("dns")));
    }

    // Moves the clock on until the call ends.
    private static async Task RunAsync(FakeServer server, Task call)
    {
        for (var i = 0; i < 1000 && !call.IsCompleted; i++)
        {
            server.Time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(2);
        }
        Assert.True(call.IsCompleted);
    }
}
