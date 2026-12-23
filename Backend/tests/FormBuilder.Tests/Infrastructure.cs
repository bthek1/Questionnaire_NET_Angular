using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using FormBuilder.FormApi.Api;
using FormBuilder.AuthApi;
using FormBuilder.FormApi.Data;
using Testcontainers.PostgreSql;

namespace FormBuilder.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:16-alpine").Build();

    // One owner for the whole run. ResetAsync keeps this user, so the session
    // cookie from one login stays valid, and no test pays for password hashing.
    public static readonly Guid OwnerId = new("0b0e0000-0000-7000-8000-000000000001");
    public static readonly Guid TenantId = new("0b0e0000-0000-7000-8000-000000000002");
    public const string OwnerEmail = "fixture-owner@example.com";

    public ApiHosts Hosts { get; private set; } = null!;
    public string ConnectionString => _pg.GetConnectionString();
    public string AuthConnectionString => new NpgsqlConnectionStringBuilder(ConnectionString) { Database = AuthSetup.DatabaseName }.ConnectionString;
    public string OwnerCookie { get; private set; } = "";

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        Hosts = new ApiHosts(new ApiFactory<AuthProgram>(ConnectionString, AuthConnectionString), new ApiFactory<Program>(ConnectionString, AuthConnectionString));
        var output = new StringWriter();
        if (await AuthApi.Cli.RunAsync(["migrate"], Hosts.Auth.Services, TextReader.Null, output) != 0
            || await FormApi.Cli.RunAsync(["migrate"], Hosts.Form.Services, TextReader.Null, output) != 0)
            throw new InvalidOperationException(output.ToString());

        using (var scope = Hosts.Auth.Services.CreateScope())
        {
            var auth = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            auth.Add(new Tenant { Id = TenantId, Name = "Fixture tenant" });
            await auth.SaveChangesAsync();
            await ProvisionAsync(TenantId);
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var created = await users.CreateAsync(
                new AppUser { Id = OwnerId, TenantId = TenantId, UserName = OwnerEmail, Email = OwnerEmail, EmailConfirmed = true }, ApiTest.Password);
            if (!created.Succeeded) throw new InvalidOperationException(string.Join(" ", created.Errors.Select(e => e.Description)));
        }
        using var client = Hosts.CreateClient(new() { HandleCookies = false });
        var login = await client.PostAsJsonAsync("/api/auth/login?useCookies=true", new { email = OwnerEmail, password = ApiTest.Password });
        login.EnsureSuccessStatusCode();
        OwnerCookie = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
    }

    // A client signed in as the fixture owner, on the main hosts or ones derived from them.
    public HttpClient OwnerClient(ApiHosts? hosts = null) => SessionClient(hosts ?? Hosts, OwnerCookie);

    // Sends a session cookie to every URL, as a careless client would, and an access token that it
    // renews through the same hosts, as the app does. A run takes longer than one token lifetime.
    public static HttpClient SessionClient(ApiHosts hosts, string session) =>
        hosts.CreateDefaultClient(new RedirectHandler(), new SessionCookies(session));

    private sealed class SessionCookies(string session) : DelegatingHandler
    {
        private string? _access;
        private long _renewed;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (_access is null || Stopwatch.GetElapsedTime(_renewed) > TimeSpan.FromMinutes(4))
            {
                using var renew = new HttpRequestMessage(HttpMethod.Post, new Uri(request.RequestUri!, "/api/auth/token"));
                renew.Headers.Add("Cookie", session);
                using var renewed = await base.SendAsync(renew, ct);
                renewed.EnsureSuccessStatusCode();
                _access = renewed.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(AccessToken.Cookie + "=")).Split(';')[0];
                _renewed = Stopwatch.GetTimestamp();
            }
            var cookies = request.Headers.TryGetValues("Cookie", out var own) ? own.Append(session) : [session];
            request.Headers.Remove("Cookie");
            request.Headers.Add("Cookie", string.Join("; ", cookies.Append(_access)));
            return await base.SendAsync(request, ct);
        }
    }

    public async Task DisposeAsync()
    {
        await Hosts.DisposeAsync();
        await _pg.DisposeAsync();
    }

    // What the first request of a new tenant starts, done here so that it does not get a 503.
    public async Task ProvisionAsync(Guid tenant)
    {
        using var scope = Hosts.Form.Services.CreateScope();
        var provisioner = Hosts.Form.Services.GetRequiredService<TenantProvisioner>();
        await provisioner.RegisterAsync(tenant, scope.ServiceProvider.GetRequiredService<RegistryDbContext>(), default);
        await provisioner.ProvisionAsync(tenant);
    }

    public string TenantConnectionString(Guid tenant) =>
        new NpgsqlConnectionStringBuilder(ConnectionString) { Database = Database.TenantName(tenant) }.ConnectionString;

    public async Task ResetAsync()
    {
        await using var tenant = new TenantDbContext(
            new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql(TenantConnectionString(TenantId)).Options);
        await tenant.Database.ExecuteSqlRawAsync("TRUNCATE command_log, outbox_messages, forms, batteries, battery_types, form_types CASCADE");
        await using var db = new RegistryDbContext(new DbContextOptionsBuilder<RegistryDbContext>().UseNpgsql(ConnectionString).Options);
        await db.Database.ExecuteSqlRawAsync("TRUNCATE old_share_links");
        // The databases of the other tenants stay until the container goes. Nothing finds them without their row.
        await db.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id <> {TenantId}");
        await using var auth = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>().UseNpgsql(AuthConnectionString).Options);
        await auth.Database.ExecuteSqlRawAsync("TRUNCATE processed_messages");
        await auth.Database.ExecuteSqlAsync($"DELETE FROM asp_net_users WHERE id <> {OwnerId}");
        await auth.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id <> {TenantId}");
        await auth.Database.ExecuteSqlAsync($"UPDATE tenants SET name = 'Fixture tenant'");
    }

    public async Task<string> CreateDatabaseAsync(string name)
    {
        // Pooled connections from an earlier test would keep the database open.
        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS {name} WITH (FORCE)", conn);
        await cmd.ExecuteNonQueryAsync();
        cmd.CommandText = $"CREATE DATABASE {name}";
        await cmd.ExecuteNonQueryAsync();
        return new NpgsqlConnectionStringBuilder(ConnectionString) { Database = name }.ConnectionString;
    }
}

// One API host with the settings of the tests. Both APIs get all of them; each reads its own.
public sealed class ApiFactory<TEntryPoint>(string connectionString, string authConnectionString) : WebApplicationFactory<TEntryPoint>
    where TEntryPoint : class
{
    // Every test client comes from one address, so the per-IP login limit is
    // raised here. AuthTests lowers it on its own host to test the limit.
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder
        .UseSetting("ConnectionStrings:Default", connectionString)
        .UseSetting("ConnectionStrings:Auth", authConnectionString)
        // The user secrets of a developer must not make the tests send real email.
        .UseSetting("SMTP_URL", "")
        .UseSetting(AuthSetup.AllowRegistration, "true")
        .UseSetting(AuthSetup.RateLimitPerMinute, "100000")
        .UseSetting(VisitorLimits.WritesPerMinute, "100000");
}

// AuthApi and FormApi in memory, as the proxy shows them to the browser: a client of these hosts
// sends /api/auth/* to AuthApi and the rest to FormApi, with one cookie jar. FormApi reads the
// public keys from this AuthApi, as it would over HTTP.
public sealed class ApiHosts : IAsyncDisposable
{
    public WebApplicationFactory<AuthProgram> Auth { get; }
    public WebApplicationFactory<Program> Form { get; }

    // While true, AuthApi answers nothing, to FormApi or to a client, as if its process had stopped.
    public bool AuthStopped { get; set; }

    // False when the AuthApi host belongs to other hosts, which dispose it.
    private readonly bool _ownsAuth;

    public ApiHosts(WebApplicationFactory<AuthProgram> auth, WebApplicationFactory<Program> form, bool ownsAuth = true)
    {
        Auth = auth;
        _ownsAuth = ownsAuth;
        Form = form.WithWebHostBuilder(b => b.ConfigureTestServices(s => s
            .AddHttpClient(AccessTokenAuth.KeysClient)
            .ConfigurePrimaryHttpMessageHandler(() => ToAuth())));
    }

    // Both APIs again, with more settings or services. Each reads what is its own.
    public ApiHosts WithWebHostBuilder(Action<IWebHostBuilder> configure) =>
        new(Auth.WithWebHostBuilder(configure), Form.WithWebHostBuilder(configure));

    // Another FormApi instance next to the same AuthApi.
    public ApiHosts WithForm(Action<IWebHostBuilder> configure) => new(Auth, Form.WithWebHostBuilder(configure), ownsAuth: false);

    // Like WebApplicationFactory.CreateClient: redirects and cookies unless the options say no.
    public HttpClient CreateClient(WebApplicationFactoryClientOptions? options = null)
    {
        options ??= new();
        var handlers = new List<DelegatingHandler>();
        if (options.AllowAutoRedirect) handlers.Add(new RedirectHandler(options.MaxAutomaticRedirections));
        if (options.HandleCookies) handlers.Add(new CookieContainerHandler());
        return Client(options.BaseAddress, [.. handlers]);
    }

    public HttpClient CreateDefaultClient(params DelegatingHandler[] handlers) => Client(new Uri("http://localhost"), handlers);

    private HttpClient Client(Uri baseAddress, DelegatingHandler[] handlers)
    {
        HttpMessageHandler inner = new ByPath(ToAuth(), Form.Server.CreateHandler());
        foreach (var handler in handlers.Reverse())
        {
            handler.InnerHandler = inner;
            inner = handler;
        }
        return new HttpClient(inner) { BaseAddress = baseAddress };
    }

    private HttpMessageHandler ToAuth() => new Stoppable(this) { InnerHandler = Auth.Server.CreateHandler() };

    public async ValueTask DisposeAsync()
    {
        await Form.DisposeAsync();
        if (_ownsAuth) await Auth.DisposeAsync();
    }

    private sealed class ByPath(HttpMessageHandler auth, HttpMessageHandler form) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _auth = new(auth);
        private readonly HttpMessageInvoker _form = new(form);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            (request.RequestUri!.AbsolutePath.StartsWith(AccessToken.AuthPrefix + "/") ? _auth : _form).SendAsync(request, ct);
    }

    private sealed class Stoppable(ApiHosts hosts) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            hosts.AuthStopped ? throw new HttpRequestException("Connection refused (AuthApi is stopped).") : base.SendAsync(request, ct);
    }
}

public sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

public sealed class MovableTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

[CollectionDefinition("db")]
public sealed class DbCollection : ICollectionFixture<PostgresFixture>;

[Collection("db")]
public abstract class ApiTest(PostgresFixture fx) : IAsyncLifetime
{
    protected PostgresFixture Fx { get; } = fx;
    // Where everyone without a session in the fixture tenant finds its public forms.
    public const string Public = "/api/tenants/0b0e0000-0000-7000-8000-000000000002";

    // Signed in as PostgresFixture.OwnerId.
    protected HttpClient Client { get; } = fx.OwnerClient();
    // No session.
    protected HttpClient Anonymous { get; } = fx.Hosts.CreateClient();

    public Task InitializeAsync() => Fx.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    // Of the fixture tenant, unless the test says otherwise.
    protected TenantDbContext Db(Guid? tenant = null) =>
        new(new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql(Fx.TenantConnectionString(tenant ?? PostgresFixture.TenantId)).Options);

    protected RegistryDbContext Catalog() =>
        new(new DbContextOptionsBuilder<RegistryDbContext>().UseNpgsql(Fx.ConnectionString).Options);

    protected AuthDbContext AuthDb() =>
        new(new DbContextOptionsBuilder<AuthDbContext>().UseNpgsql(Fx.AuthConnectionString).Options);

    // Form types and battery types belong to the fixture tenant unless the test says otherwise.
    protected async Task<T> Seed<T>(T entity) where T : class
    {
        if (entity is FormType type && type.TenantId == Guid.Empty) type.TenantId = PostgresFixture.TenantId;
        if (entity is BatteryType batteryType && batteryType.TenantId == Guid.Empty) batteryType.TenantId = PostgresFixture.TenantId;
        await using var db = Db((entity as FormType)?.TenantId ?? (entity as BatteryType)?.TenantId);
        db.Add(entity);
        await db.SaveChangesAsync();
        return entity;
    }

    // Types of another tenant in the database of the fixture tenant, as after a wrong connection.
    // The tenant filter of each query must still hide them.
    protected async Task AddStray(params object[] entities)
    {
        await using var db = Db();
        db.AddRange(entities);
        foreach (var type in db.ChangeTracker.Entries<FormType>()) type.Entity.TenantId = Guid.NewGuid();
        foreach (var type in db.ChangeTracker.Entries<BatteryType>()) type.Entity.TenantId = Guid.NewGuid();
        await db.SaveChangesAsync();
    }

    protected static async Task<JsonNode> Body(HttpResponseMessage r) =>
        JsonNode.Parse(await r.Content.ReadAsStringAsync())!;

    // The rows of a list endpoint's page.
    protected static async Task<JsonArray> Rows(HttpResponseMessage r) =>
        (await Body(r))["items"]!.AsArray();

    // The "errors" map of a 400 validation problem.
    protected static async Task<JsonNode> Errors(HttpResponseMessage r)
    {
        Assert.Equal(400, (int)r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType?.MediaType);
        return (await Body(r))["errors"]!;
    }

    protected static async Task AssertProblem(HttpResponseMessage r, int status, string detail)
    {
        Assert.Equal(status, (int)r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType?.MediaType);
        var body = await Body(r);
        Assert.Equal(status, (int?)body["status"]);
        Assert.Equal(detail, (string?)body["detail"]);
    }

    public const string Password = "correct horse battery";

    protected static Task<HttpResponseMessage> Register(HttpClient client, string email, string password = Password) =>
        client.PostAsJsonAsync("/api/auth/register", new { email, password });

    // Then asks for an access token, as the app does. A client without a cookie jar gets none.
    protected static async Task<HttpResponseMessage> LogIn(HttpClient client, string email, string password = Password)
    {
        var login = await client.PostAsJsonAsync("/api/auth/login?useCookies=true", new { email, password });
        if (login.IsSuccessStatusCode) await client.PostAsync("/api/auth/token", null);
        return login;
    }

    // A client holding the session cookie of a new user.
    protected async Task<HttpClient> SignedInClient(string email = "owner@example.com", bool register = true)
    {
        var client = Fx.Hosts.CreateClient();
        if (register) Assert.Equal(200, (int)(await Register(client, email)).StatusCode);
        Assert.Equal(200, (int)(await LogIn(client, email)).StatusCode);
        await Fx.ProvisionAsync((Guid)(await Body(await client.GetAsync("/api/auth/me")))["tenantId"]!);
        return client;
    }

    // A user of another tenant, and the public URL of that tenant.
    protected async Task<(HttpClient Client, string Public)> OtherTenant(string email = "other@example.com")
    {
        var client = await SignedInClient(email);
        return (client, $"/api/tenants/{(await Body(await client.GetAsync("/api/auth/me")))["tenantId"]}");
    }

    public const string ColleagueEmail = "colleague@example.com";

    // A second user in the fixture tenant, made the way an admin makes one.
    protected async Task<HttpClient> ColleagueClient()
    {
        var output = new StringWriter();
        var code = await AuthApi.Cli.RunAsync(["create-user", ColleagueEmail, PostgresFixture.OwnerEmail], Fx.Hosts.Auth.Services, new StringReader(Password), output);
        Assert.True(code == 0, output.ToString());
        return await SignedInClient(ColleagueEmail, register: false);
    }

    protected Task<HttpResponseMessage> PostJson(string url, string json) =>
        Client.PostAsync(url, new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

    // A body that does not bind (wrong JSON type) is a 400 problem without an "errors" map.
    protected static async Task AssertUnreadableBody(HttpResponseMessage r)
    {
        Assert.Equal(400, (int)r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType?.MediaType);
        Assert.Null((await Body(r))["errors"]);
    }

    protected Task<HttpResponseMessage> Patch(string url, object body) =>
        Client.PatchAsJsonAsync(url, body);

    protected static FormType NewType(string title = "Test Form", string? json = null) => new()
    {
        Title = title,
        FormJson = json ??
            """{"pages": [{"elements": [{"type": "text", "name": "q1", "title": "Question 1"}]}]}""",
    };

    protected static bool JsonEquals(JsonNode? a, string json) =>
        JsonNode.DeepEquals(a, JsonNode.Parse(json));

    protected static bool JsonEquals(string stored, string json) =>
        JsonNode.DeepEquals(JsonNode.Parse(stored), JsonNode.Parse(json));

    protected static JsonSerializerOptions Web { get; } = new(JsonSerializerDefaults.Web);

    // A row of the respondent log (issue #31), seeded without the API. The type is the event type of the wire.
    protected static CommandLogEntry RespondentRow(Guid formId, int seq, string type, string payloadJson, DateTime clientAt, DateTime serverAt) => new()
    {
        TenantId = PostgresFixture.TenantId, At = serverAt, Command = RespondentCommands.ByEventType[type],
        Entity = "form", EntityId = formId, Action = CommandLogEntry.Recorded,
        Seq = seq, ClientAt = clientAt, PayloadJson = payloadJson,
    };
}

public static class Routes
{
    // The route of an endpoint as a URL path. A controller's attribute route has no leading "/",
    // and the root of a Minimal API group ends in one.
    public static string PathOf(Microsoft.AspNetCore.Routing.RouteEndpoint e) => "/" + e.RoutePattern.RawText!.Trim('/');
}
