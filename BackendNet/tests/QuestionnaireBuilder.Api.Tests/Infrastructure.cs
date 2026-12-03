using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using QuestionnaireBuilder.Api.Data;
using Testcontainers.PostgreSql;

namespace QuestionnaireBuilder.Api.Tests;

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
            "TRUNCATE questionnaires_questionnaire, questionnaires_battery, " +
            "questionnaires_batterytype, questionnaires_questionnairetype");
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

    protected Task<HttpResponseMessage> Patch(string url, object body) =>
        Client.PatchAsJsonAsync(url, body);

    protected static QuestionnaireType NewType(string title = "Test Questionnaire", string? json = null) => new()
    {
        Title = title,
        QuestionnaireJson = json ??
            """{"pages": [{"elements": [{"type": "text", "name": "q1", "title": "Question 1"}]}]}""",
    };

    protected static bool JsonEquals(JsonNode? a, string json) =>
        JsonNode.DeepEquals(a, JsonNode.Parse(json));

    protected static bool JsonEquals(string stored, string json) =>
        JsonNode.DeepEquals(JsonNode.Parse(stored), JsonNode.Parse(json));

    protected static JsonSerializerOptions Web { get; } = new(JsonSerializerDefaults.Web);
}
