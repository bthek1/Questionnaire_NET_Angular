using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;
using Testcontainers.PostgreSql;

namespace FormBuilder.Api.Tests;

// For what only the one database can hold: types without a tenant, and keys from a type to its tenant.
public sealed class SingleDatabaseFactAttribute : FactAttribute
{
    public SingleDatabaseFactAttribute()
    {
        if (PostgresFixture.Split) Skip = "Runs with `just net-test-single`.";
    }
}

// For what only separate databases can show, such as one of them that is down.
public sealed class SplitDatabasesFactAttribute : FactAttribute
{
    public SplitDatabasesFactAttribute()
    {
        if (!PostgresFixture.Split) Skip = "Runs with `just net-test`.";
    }
}

public sealed class PostgresFixture : IAsyncLifetime
{
    // The suite runs with a database per tenant. TEST_SPLIT_DATABASES=false (`just net-test-single`)
    // runs the same tests on the one database that is still the default (issue #22).
    public static readonly bool Split = Environment.GetEnvironmentVariable("TEST_SPLIT_DATABASES") != "false";

    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:16-alpine").Build();

    // One owner for the whole run. ResetAsync keeps this user, so the session
    // cookie from one login stays valid, and no test pays for password hashing.
    public static readonly Guid OwnerId = new("0b0e0000-0000-7000-8000-000000000001");
    public static readonly Guid TenantId = new("0b0e0000-0000-7000-8000-000000000002");
    public const string OwnerEmail = "fixture-owner@example.com";

    public ApiFactory Factory { get; private set; } = null!;
    public string ConnectionString => _pg.GetConnectionString();
    public string OwnerCookie { get; private set; } = "";

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        Factory = new ApiFactory(ConnectionString);
        var output = new StringWriter();
        if (await Cli.RunAsync(["migrate"], Factory.Services, TextReader.Null, output) != 0) throw new InvalidOperationException(output.ToString());

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            db.Add(new Tenant { Id = TenantId, Name = "Fixture tenant" });
            await db.SaveChangesAsync();
            await ProvisionAsync(TenantId);
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var created = await users.CreateAsync(
                new AppUser { Id = OwnerId, TenantId = TenantId, UserName = OwnerEmail, Email = OwnerEmail, EmailConfirmed = true }, ApiTest.Password);
            if (!created.Succeeded) throw new InvalidOperationException(string.Join(" ", created.Errors.Select(e => e.Description)));
        }
        using var client = Factory.CreateClient(new() { HandleCookies = false });
        var login = await client.PostAsJsonAsync("/api/auth/login?useCookies=true", new { email = OwnerEmail, password = ApiTest.Password });
        login.EnsureSuccessStatusCode();
        OwnerCookie = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
    }

    // A client signed in as the fixture owner, on the main host or one derived from it.
    public HttpClient OwnerClient(WebApplicationFactory<Program>? host = null)
    {
        var client = (host ?? Factory).CreateClient(new() { HandleCookies = false });
        client.DefaultRequestHeaders.Add("Cookie", OwnerCookie);
        return client;
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _pg.DisposeAsync();
    }

    // So that the first request after a registration does not get a 503.
    public Task ProvisionAsync(Guid tenant) =>
        Split ? Factory.Services.GetRequiredService<TenantProvisioner>().ProvisionAsync(tenant) : Task.CompletedTask;

    public string TenantConnectionString(Guid tenant) =>
        Split ? new NpgsqlConnectionStringBuilder(ConnectionString) { Database = Database.TenantName(tenant) }.ConnectionString : ConnectionString;

    // The whole schema, for the migrations. Tests of the app use Db() and Catalog().
    public AppDbContext NewDb(string? connectionString = null) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString ?? ConnectionString).Options);

    public async Task ResetAsync()
    {
        await using var tenant = new TenantDbContext(
            new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql(TenantConnectionString(TenantId)).Options);
        await tenant.Database.ExecuteSqlRawAsync("TRUNCATE outbox_messages, form_events, forms, batteries, battery_types, form_types CASCADE");
        await using var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(ConnectionString).Options);
        await db.Database.ExecuteSqlRawAsync("TRUNCATE processed_messages");
        if (Split) await db.Database.ExecuteSqlRawAsync("TRUNCATE old_share_links");
        // The databases of the other tenants stay until the container goes. Nothing finds them without their row.
        await db.Database.ExecuteSqlAsync($"DELETE FROM asp_net_users WHERE id <> {OwnerId}");
        await db.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id <> {TenantId}");
        await db.Database.ExecuteSqlAsync($"UPDATE tenants SET name = 'Fixture tenant'");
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

public sealed class ApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    // Every test client comes from one address, so the per-IP login limit is
    // raised here. AuthTests lowers it on its own host to test the limit.
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder
        .UseSetting("ConnectionStrings:Default", connectionString)
        .UseSetting(Database.SplitDatabases, PostgresFixture.Split.ToString())
        // The user secrets of a developer must not make the tests send real email.
        .UseSetting("SMTP_URL", "")
        .UseSetting(AuthSetup.AllowRegistration, "true")
        .UseSetting(AuthSetup.RateLimitPerMinute, "100000")
        .UseSetting(AuthSetup.VisitorWritesPerMinute, "100000");
}

public sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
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
    protected HttpClient Anonymous { get; } = fx.Factory.CreateClient();

    public Task InitializeAsync() => Fx.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    // Of the fixture tenant, unless the test says otherwise.
    protected TenantDbContext Db(Guid? tenant = null) =>
        new(new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql(Fx.TenantConnectionString(tenant ?? PostgresFixture.TenantId)).Options);

    protected CatalogDbContext Catalog() =>
        new(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(Fx.ConnectionString).Options);

    // Form types and battery types belong to the fixture tenant unless the test says otherwise.
    protected async Task<T> Seed<T>(T entity) where T : class
    {
        if (entity is FormType { TenantId: null } type) type.TenantId = PostgresFixture.TenantId;
        if (entity is BatteryType { TenantId: null } batteryType) batteryType.TenantId = PostgresFixture.TenantId;
        await using var db = Db((entity as FormType)?.TenantId ?? (entity as BatteryType)?.TenantId);
        db.Add(entity);
        await db.SaveChangesAsync();
        return entity;
    }

    // Rows that nobody may see: types of no tenant, from before accounts. A tenant's own database
    // cannot hold those, so there they get a tenant that does not exist.
    protected async Task AddStray(params object[] entities)
    {
        await using DbContext db = PostgresFixture.Split ? Db() : Fx.NewDb();
        db.AddRange(entities);
        if (PostgresFixture.Split)
        {
            foreach (var type in db.ChangeTracker.Entries<FormType>()) type.Entity.TenantId = Guid.NewGuid();
            foreach (var type in db.ChangeTracker.Entries<BatteryType>()) type.Entity.TenantId = Guid.NewGuid();
        }
        db.ChangeTracker.StampTimes(DateTime.UtcNow);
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

    protected static Task<HttpResponseMessage> LogIn(HttpClient client, string email, string password = Password) =>
        client.PostAsJsonAsync("/api/auth/login?useCookies=true", new { email, password });

    // A client holding the session cookie of a new user.
    protected async Task<HttpClient> SignedInClient(string email = "owner@example.com", bool register = true)
    {
        var client = Fx.Factory.CreateClient();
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
        var code = await Cli.RunAsync(["create-user", ColleagueEmail, PostgresFixture.OwnerEmail], Fx.Factory.Services, new StringReader(Password), output);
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
}
