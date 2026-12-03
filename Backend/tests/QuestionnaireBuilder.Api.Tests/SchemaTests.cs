using Microsoft.EntityFrameworkCore;
using Npgsql;
using QuestionnaireBuilder.Api.Data;

namespace QuestionnaireBuilder.Api.Tests;

public class SchemaTests(PostgresFixture fx) : ApiTest(fx)
{
    // django_schema.sql: tables built from the Django models.
    // django_schema_migrated.sql: the real dev database, built through the full migration history.
    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public async Task Health_returns_ok()
    {
        var r = await Client.GetAsync("/api/health/");
        Assert.Equal(200, (int)r.StatusCode);
        Assert.Equal("ok", (string?)(await Body(r))["status"]);
    }

    [Theory]
    [InlineData("django_schema.sql")]
    [InlineData("django_schema_migrated.sql")]
    public async Task Adopted_django_database_matches_fresh_ef_database(string fixture)
    {
        var django = await AdoptDjangoDatabaseAsync("schema_django", fixture);
        var fresh = await Fx.CreateDatabaseAsync("schema_fresh");
        await using (var db = Fx.NewDb(fresh)) await Database.MigrateAsync(db);

        var expected = await DescribeAsync(fresh);
        var actual = await DescribeAsync(django);

        Assert.Equal(expected, actual);
        Assert.Equal(await TablesAsync(fresh), await TablesAsync(django));
        Assert.Contains(expected, l => l.Contains("ON DELETE CASCADE"));
        Assert.Contains(expected, l => l.Contains("ON DELETE SET NULL"));
    }

    [Theory]
    [InlineData("django_schema.sql")]
    [InlineData("django_schema_migrated.sql")]
    public async Task Adoption_keeps_existing_rows_and_enables_cascade_deletes(string fixture)
    {
        var cs = await Fx.CreateDatabaseAsync("adopt_data");
        await ExecAsync(cs, Fixture(fixture) + """
            INSERT INTO questionnaires_questionnairetype (id, owner_id, title, questionnaire_json, created_at, updated_at)
            VALUES ('11111111-1111-1111-1111-111111111111', NULL, 'Old', '{"pages": []}', now(), now());
            INSERT INTO questionnaires_questionnaire (id, questionnaire_type_id, battery_id, battery_order, name, share_token,
                answers_json, questionnaire_json_snapshot, metrics_json, submitted_at, created_at, updated_at)
            VALUES ('22222222-2222-2222-2222-222222222222', '11111111-1111-1111-1111-111111111111', NULL, NULL,
               '', '33333333-3333-3333-3333-333333333333', '{}', '{}', '{}', NULL, now(), now());
            """);

        await using (var db = Fx.NewDb(cs)) await Database.MigrateAsync(db);

        await using var check = Fx.NewDb(cs);
        Assert.Equal("Old", (await check.QuestionnaireTypes.SingleAsync()).Title);
        await check.QuestionnaireTypes.ExecuteDeleteAsync();
        Assert.Equal(0, await check.Questionnaires.CountAsync());
    }

    [Fact]
    public async Task Migrate_twice_is_a_no_op()
    {
        var cs = await AdoptDjangoDatabaseAsync("adopt_twice", "django_schema_migrated.sql");
        await using var db = Fx.NewDb(cs);
        Assert.False(await DjangoAdoption.BaselineIfDjangoSchemaAsync(db));
        await Database.MigrateAsync(db);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task Entities_round_trip_with_nested_json_and_utc_timestamps()
    {
        var json = """{"pages": [{"name": "p1", "elements": [{"type": "matrix", "rows": ["a", "b"], "nested": {"x": [1, 2.5, null, true]}}]}]}""";
        var type = await Seed(NewType("Round trip", json));
        var bt = await Seed(new BatteryType { Title = "BT", QuestionnaireTypeIds = $"[\"{type.Id}\"]" });
        var battery = await Seed(new Battery { BatteryTypeId = bt.Id, Name = "B" });
        var q = await Seed(new Questionnaire
        {
            QuestionnaireTypeId = type.Id, BatteryId = battery.Id, BatteryOrder = 0,
            AnswersJson = """{"q1": ["x", "y"]}""", MetricsJson = """{"score": 4.5}""",
        });

        await using var db = Db();
        var loaded = await db.Questionnaires.Include(x => x.QuestionnaireType).Include(x => x.Battery)
            .SingleAsync(x => x.Id == q.Id);
        Assert.True(JsonEquals(loaded.QuestionnaireType.QuestionnaireJson, json));
        Assert.True(JsonEquals(loaded.AnswersJson, """{"q1": ["x", "y"]}"""));
        Assert.Equal(battery.ShareToken, loaded.Battery!.ShareToken);
        Assert.Equal(DateTimeKind.Utc, loaded.CreatedAt.Kind);
        Assert.Equal(q.CreatedAt, loaded.CreatedAt);
        Assert.Null(loaded.SubmittedAt);
    }

    [Fact]
    public async Task Updated_at_changes_on_save_and_created_at_does_not()
    {
        var type = await Seed(NewType());
        await Task.Delay(5);
        await using var db = Db();
        var loaded = await db.QuestionnaireTypes.SingleAsync();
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
        db.Add(new Questionnaire { QuestionnaireTypeId = type.Id, BatteryOrder = -1 });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private async Task<string> AdoptDjangoDatabaseAsync(string name, string fixture)
    {
        var cs = await Fx.CreateDatabaseAsync(name);
        await ExecAsync(cs, Fixture(fixture));
        await using var db = Fx.NewDb(cs);
        Assert.True(await DjangoAdoption.BaselineIfDjangoSchemaAsync(db));
        await Database.MigrateAsync(db);
        return cs;
    }

    private static async Task ExecAsync(string cs, string sql)
    {
        await using var conn = new NpgsqlConnection(cs);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static Task<List<string>> TablesAsync(string cs) => QueryAsync(cs,
        "SELECT tablename FROM pg_tables WHERE schemaname = 'public' ORDER BY 1");

    // Columns, constraints and indexes of the app tables.
    private static Task<List<string>> DescribeAsync(string cs) => QueryAsync(cs, """
            SELECT 'col ' || table_name || '.' || column_name || ' ' || data_type || ' ' ||
                   coalesce(character_maximum_length::text, '') || ' ' || is_nullable || ' ' || coalesce(column_default, '')
            FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name LIKE 'questionnaires\_%'
            UNION ALL
            SELECT 'con ' || conrelid::regclass::text || ' ' || conname || ' ' || pg_get_constraintdef(oid)
            FROM pg_constraint
            WHERE conrelid::regclass::text LIKE 'questionnaires\_%'
            UNION ALL
            SELECT 'idx ' || indexdef FROM pg_indexes
            WHERE schemaname = 'public' AND tablename LIKE 'questionnaires\_%'
            ORDER BY 1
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
