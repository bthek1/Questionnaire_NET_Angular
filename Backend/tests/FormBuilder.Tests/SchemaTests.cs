using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Npgsql;
using FormBuilder.FormApi.Auth;
using FormBuilder.FormApi.Data;

namespace FormBuilder.Tests;

public class SchemaTests(PostgresFixture fx) : ApiTest(fx)
{
    [Fact]
    public async Task Health_returns_ok()
    {
        var r = await Client.GetAsync("/api/health");
        Assert.Equal(200, (int)r.StatusCode);
        Assert.Equal("ok", (string?)(await Body(r))["status"]);
    }

    // Each new database has exactly the tables, keys, indexes and checks of its model.
    [Fact]
    public async Task A_new_catalog_matches_its_model()
    {
        var cs = await Fx.CreateDatabaseAsync("schema_catalog");
        await using var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(cs).Options);
        await db.Database.MigrateAsync();

        Assert.Equal(
            ["__EFMigrationsHistory", "asp_net_user_claims", "asp_net_user_logins", "asp_net_user_tokens", "asp_net_users",
             "data_protection_keys", "old_share_links", "processed_messages", "tenants"],
            await TablesAsync(cs));
        await AssertNamesMatch(db, cs);
    }

    [Fact]
    public async Task A_new_auth_database_matches_its_model()
    {
        var cs = await Fx.CreateDatabaseAsync("schema_auth");
        await using var db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>().UseNpgsql(cs).Options);
        await db.Database.MigrateAsync();

        Assert.Equal(
            ["__EFMigrationsHistory", "asp_net_user_claims", "asp_net_user_logins", "asp_net_user_tokens", "asp_net_users",
             "data_protection_keys", "processed_messages", "signing_keys", "tenants"],
            await TablesAsync(cs));
        await AssertNamesMatch(db, cs);
    }

    [Fact]
    public void The_auth_database_has_its_own_name_and_a_small_pool()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection([new("DB_HOST", "db"), new("AUTH_DB_NAME", "auth_two")]).Build();
        var cs = new NpgsqlConnectionStringBuilder(AuthSetup.ConnectionString(config));
        Assert.Equal(("db", "auth_two", 10), (cs.Host, cs.Database, cs.MaxPoolSize));

        var standard = new ConfigurationBuilder().Build();
        Assert.Equal("form_builder_auth", new NpgsqlConnectionStringBuilder(AuthSetup.ConnectionString(standard)).Database);
    }

    [Fact]
    public async Task A_new_tenant_database_matches_its_model()
    {
        var cs = await Fx.CreateDatabaseAsync("schema_tenant");
        await using var db = new TenantDbContext(new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql(cs).Options);
        await db.Database.MigrateAsync();

        Assert.Equal(
            ["__EFMigrationsHistory", "batteries", "battery_types", "form_events", "form_types", "forms", "outbox_messages"],
            await TablesAsync(cs));
        var fks = await ForeignKeysAsync(cs);
        Assert.Contains(fks, l => l.Contains("ON DELETE CASCADE"));
        Assert.Contains(fks, l => l.Contains("ON DELETE SET NULL"));
        await AssertNamesMatch(db, cs);
    }

    private static async Task AssertNamesMatch(DbContext db, string cs)
    {
        Assert.False(db.Database.HasPendingModelChanges());

        var expected = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var entity in db.GetService<IDesignTimeModel>().Model.GetEntityTypes())
        {
            foreach (var key in entity.GetKeys()) expected.Add(key.GetName()!);
            foreach (var fk in entity.GetForeignKeys()) expected.Add(fk.GetConstraintName()!);
            foreach (var index in entity.GetIndexes()) expected.Add(index.GetDatabaseName()!);
            foreach (var check in entity.GetCheckConstraints()) expected.Add(check.Name!);
        }

        var actual = await QueryAsync(cs, """
            SELECT conname::text FROM pg_constraint c JOIN pg_namespace n ON n.oid = c.connamespace
            WHERE n.nspname = 'public' AND conrelid::regclass::text <> '"__EFMigrationsHistory"'
            UNION
            SELECT indexname::text FROM pg_indexes
            WHERE schemaname = 'public' AND tablename <> '__EFMigrationsHistory'
            """);

        Assert.Equal(expected, new SortedSet<string>(actual, StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_tenant_with_users_cannot_be_deleted()
    {
        await SignedInClient("leaver@example.com");
        await using var db = AuthDb();
        var tenant = (await db.Users.SingleAsync(x => x.Email == "leaver@example.com")).TenantId;

        await Assert.ThrowsAsync<PostgresException>(() => db.Tenants.Where(x => x.Id == tenant).ExecuteDeleteAsync());
    }

    [Fact]
    public async Task Entities_round_trip_with_nested_json_and_utc_timestamps()
    {
        var json = """{"pages": [{"name": "p1", "elements": [{"type": "matrix", "rows": ["a", "b"], "nested": {"x": [1, 2.5, null, true]}}]}]}""";
        var type = await Seed(NewType("Round trip", json));
        var bt = await Seed(new BatteryType { Title = "BT", FormTypeIds = [type.Id] });
        var battery = await Seed(new Battery { BatteryTypeId = bt.Id, Name = "B" });
        var q = await Seed(new Form
        {
            FormTypeId = type.Id, BatteryId = battery.Id, BatteryOrder = 0,
            AnswersJson = """{"q1": ["x", "y"]}""", MetricsJson = """{"score": 4.5}""",
        });

        await using var db = Db();
        var loaded = await db.Forms.Include(x => x.FormType).Include(x => x.Battery)
            .SingleAsync(x => x.Id == q.Id);
        Assert.True(JsonEquals(loaded.FormType.FormJson, json));
        Assert.True(JsonEquals(loaded.AnswersJson, """{"q1": ["x", "y"]}"""));
        Assert.Equal(battery.ShareToken, loaded.Battery!.ShareToken);
        Assert.Equal(DateTimeKind.Utc, loaded.CreatedAt.Kind);
        Assert.Equal(q.CreatedAt, loaded.CreatedAt);
        Assert.Null(loaded.SubmittedAt);
    }

    [Fact]
    public async Task Timestamps_come_from_the_injected_time_provider()
    {
        var at = new DateTimeOffset(2030, 5, 6, 7, 8, 9, TimeSpan.Zero);
        await using var db = new TenantDbContext(
            new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql(Fx.TenantConnectionString(PostgresFixture.TenantId)).Options, new FixedTime(at));
        var type = NewType();
        type.TenantId = PostgresFixture.TenantId;
        db.Add(type);
        await db.SaveChangesAsync();
        Assert.Equal(at.UtcDateTime, type.CreatedAt);
        Assert.Equal(at.UtcDateTime, type.UpdatedAt);
    }

    [Fact]
    public async Task Updated_at_changes_on_save_and_created_at_does_not()
    {
        var type = await Seed(NewType());
        await Task.Delay(5);
        await using var db = Db();
        var loaded = await db.FormTypes.SingleAsync();
        loaded.Title = "Changed";
        await db.SaveChangesAsync();
        Assert.Equal(type.CreatedAt, loaded.CreatedAt);
        Assert.True(loaded.UpdatedAt > type.UpdatedAt);
    }

    [Fact]
    public async Task Battery_order_must_not_be_negative()
    {
        var type = await Seed(NewType());
        await using var db = Db();
        db.Add(new Form { FormTypeId = type.Id, BatteryOrder = -1 });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private static Task<List<string>> TablesAsync(string cs) => QueryAsync(cs,
        "SELECT tablename FROM pg_tables WHERE schemaname = 'public' ORDER BY 1");

    private static Task<List<string>> ForeignKeysAsync(string cs) => QueryAsync(cs, """
            SELECT conrelid::regclass::text || ' ' || conname || ' ' || pg_get_constraintdef(oid)
            FROM pg_constraint WHERE contype = 'f' ORDER BY 1
            """);

    private static async Task<List<string>> QueryAsync(string cs, string sql)
    {
        await using var conn = new NpgsqlConnection(cs);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync()) rows.Add(reader.GetString(0));
        return rows;
    }
}
