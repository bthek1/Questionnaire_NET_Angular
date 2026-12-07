using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using FormBuilder.Api.Data;
using Testcontainers.PostgreSql;

namespace FormBuilder.Api.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:16-alpine").Build();

    public ApiFactory Factory { get; private set; } = null!;
    public string ConnectionString => _pg.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        Factory = new ApiFactory(ConnectionString);
        await using var db = NewDb();
        await Database.MigrateAsync(db);
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _pg.DisposeAsync();
    }

    public AppDbContext NewDb(string? connectionString = null) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString ?? ConnectionString).Options);

    public async Task ResetAsync()
    {
        await using var db = NewDb();
        await db.Database.ExecuteSqlRawAsync(
            "TRUNCATE form_events, forms, batteries, battery_types, form_types");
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
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("ConnectionStrings:Default", connectionString);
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
    protected HttpClient Client { get; } = fx.Factory.CreateClient();

    public Task InitializeAsync() => Fx.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    protected AppDbContext Db() => Fx.NewDb();

    protected async Task<T> Seed<T>(T entity) where T : class
    {
        await using var db = Db();
        db.Add(entity);
        await db.SaveChangesAsync();
        return entity;
    }

    protected static async Task<JsonNode> Body(HttpResponseMessage r) =>
        JsonNode.Parse(await r.Content.ReadAsStringAsync())!;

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
