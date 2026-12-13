using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

public class SchemaTests(PostgresFixture fx) : ApiTest(fx)
{
    [Fact]
    public async Task Health_returns_ok()
    {
        var r = await Client.GetAsync("/api/health");
        Assert.Equal(200, (int)r.StatusCode);
        Assert.Equal("ok", (string?)(await Body(r))["status"]);
    }

    [Fact]
    public async Task Fresh_database_has_the_app_tables_and_cascade_rules()
    {
        var cs = await Fx.CreateDatabaseAsync("schema_fresh");
        await using (var db = Fx.NewDb(cs)) await Database.MigrateAsync(db);

        Assert.Equal(
            ["__EFMigrationsHistory", "asp_net_user_claims", "asp_net_user_logins", "asp_net_user_tokens", "asp_net_users",
             "batteries", "battery_types", "data_protection_keys", "form_events", "form_types", "forms",
             "outbox_messages", "processed_messages", "tenants"],
            await TablesAsync(cs));
        var fks = await ForeignKeysAsync(cs);
        Assert.Contains(fks, l => l.Contains("ON DELETE CASCADE"));
        Assert.Contains(fks, l => l.Contains("ON DELETE SET NULL"));
    }

    // The rename migrations use raw SQL, so EF cannot check them against the model.
    // Every key, foreign key and index name the model expects must exist in the database.
    [Fact]
    public async Task Migrated_constraint_and_index_names_match_the_model()
    {
        var cs = await Fx.CreateDatabaseAsync("names_app");
        await using (var db = Fx.NewDb(cs))
        {
            await Database.MigrateAsync(db);
            await AssertNamesMatch(db, cs);
        }
        cs = await Fx.CreateDatabaseAsync("names_catalog");
        await using (var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(cs).Options))
        {
            await db.Database.MigrateAsync();
            await AssertNamesMatch(db, cs);
        }
        cs = await Fx.CreateDatabaseAsync("names_tenant");
        await using (var db = new TenantDbContext(new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql(cs).Options))
        {
            await db.Database.MigrateAsync();
            await AssertNamesMatch(db, cs);
        }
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

    // The app's two contexts never share a table, so no query can join them, and together they
    // are the one database of Tenancy:SplitDatabases=false. Only the keys from the types to the
    // tenant cross the line, and old_share_links is of no use before the split.
    [Fact]
    public void The_catalog_and_tenant_models_split_the_schema()
    {
        using var app = Fx.NewDb();
        using var catalog = Catalog();
        using var tenant = Db();

        Assert.Empty(Schema(catalog).Keys.Intersect(Schema(tenant).Keys));
        var split = Schema(catalog).Concat(Schema(tenant)).ToDictionary();
        foreach (var table in new[] { "form_types", "battery_types" })
        {
            split[table].Add($"fk_{table}_tenants_tenant_id");
            split[table].Add($"ix_{table}_tenant_id");
            Assert.True(split[table].Remove("tenant_id uuid not null"));
            split[table].Add("tenant_id uuid null");
        }
        Assert.True(split.Remove("old_share_links"));
        var whole = Schema(app);
        Assert.Equal(whole.Keys.Order(), split.Keys.Order());
        Assert.All(whole, t => Assert.Equal(t.Value, split[t.Key]));
    }

    // The columns, keys, indexes and check constraints of each table in the model.
    private static Dictionary<string, SortedSet<string>> Schema(DbContext db) =>
        db.GetService<IDesignTimeModel>().Model.GetRelationalModel().Tables.ToDictionary(t => t.Name, t => new SortedSet<string>(
        [
            .. t.Columns.Select(c => $"{c.Name} {c.StoreType} {(c.IsNullable ? "null" : "not null")}"),
            .. t.UniqueConstraints.Select(c => c.Name),
            .. t.ForeignKeyConstraints.Select(c => c.Name),
            .. t.Indexes.Select(i => $"{i.Name}"),
            .. t.CheckConstraints.Select(c => c.Name!),
        ], StringComparer.Ordinal));

    // A database migrated before UseSnakeCaseNamingConvention has PascalCase
    // history columns. Migrate must rename them, not fail or re-run migrations.
    [Fact]
    public async Task Migrate_renames_old_history_columns()
    {
        var cs = await Fx.CreateDatabaseAsync("old_history");
        await using var db = Fx.NewDb(cs);
        await Database.MigrateAsync(db);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "__EFMigrationsHistory" RENAME COLUMN migration_id TO "MigrationId";
            ALTER TABLE "__EFMigrationsHistory" RENAME COLUMN product_version TO "ProductVersion";
            """);

        await Database.MigrateAsync(db);

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Contains("migration_id", await QueryAsync(cs,
            "SELECT column_name::text FROM information_schema.columns WHERE table_name = '__EFMigrationsHistory'"));
    }

    [Fact]
    public async Task Migrate_twice_is_a_no_op()
    {
        var cs = await Fx.CreateDatabaseAsync("migrate_twice");
        await using var db = Fx.NewDb(cs);
        await Database.MigrateAsync(db);
        await Database.MigrateAsync(db);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task Form_type_ids_migrate_from_jsonb_keeping_order_and_dropping_junk()
    {
        var cs = await Fx.CreateDatabaseAsync("schema_uuid_array");
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        await using (var db = Fx.NewDb(cs))
        {
            await db.GetService<IMigrator>().MigrateAsync("RenameTablesToDotNetNames");
            await using var conn = new NpgsqlConnection(cs);
            await conn.OpenAsync();
            await using var insert = new NpgsqlCommand($$"""
                INSERT INTO battery_types (id, title, form_type_ids, created_at, updated_at) VALUES
                ('{{Guid.NewGuid()}}', 'list', '["{{b}}", 5, "junk", "{{a}}", "{{b}}"]', now(), now()),
                ('{{Guid.NewGuid()}}', 'object', '{}', now(), now());
                """, conn);
            await insert.ExecuteNonQueryAsync();
            await Database.MigrateAsync(db);
        }

        await using var check = Fx.NewDb(cs);
        var ids = await check.BatteryTypes.OrderBy(x => x.Title).Select(x => x.FormTypeIds).ToListAsync();
        Assert.Equal([[b, a, b], []], ids);
    }

    // The flag keeps its meaning under its new name: it decides what a share token may rename.
    [Fact]
    public async Task Removing_public_forms_keeps_who_created_a_form()
    {
        var cs = await Fx.CreateDatabaseAsync("schema_public_forms");
        await using (var db = Fx.NewDb(cs))
        {
            await db.GetService<IMigrator>().MigrateAsync("AddFormEventVisitor");
            await using var conn = new NpgsqlConnection(cs);
            await conn.OpenAsync();
            var type = Guid.NewGuid();
            await using var insert = new NpgsqlCommand($$"""
                INSERT INTO form_types (id, title, form_json, created_at, updated_at) VALUES
                ('{{type}}', 'Old', '{}', now(), now());
                INSERT INTO forms (id, form_type_id, name, share_token, answers_json, form_json_snapshot, metrics_json, is_public, is_public_response, created_at, updated_at) VALUES
                ('{{Guid.NewGuid()}}', '{{type}}', 'owner', '{{Guid.NewGuid()}}', '{}', '{}', '{}', true, false, now(), now()),
                ('{{Guid.NewGuid()}}', '{{type}}', 'visitor', '{{Guid.NewGuid()}}', '{}', '{}', '{}', false, true, now(), now());
                """, conn);
            await insert.ExecuteNonQueryAsync();
            await Database.MigrateAsync(db);
        }

        await using var check = Fx.NewDb(cs);
        var forms = await check.Forms.OrderBy(x => x.Name).ToListAsync();
        Assert.Equal([("owner", false), ("visitor", true)], forms.Select(f => (f.Name, f.CreatedByVisitor)));
    }

    // Every user keeps exactly their own types, and a row without an owner stays without one.
    [Fact]
    public async Task Adding_tenants_gives_each_user_a_tenant_with_their_types()
    {
        var cs = await Fx.CreateDatabaseAsync("schema_tenants");
        var (ann, ben) = (Guid.NewGuid(), Guid.NewGuid());
        await using (var db = Fx.NewDb(cs))
        {
            await db.GetService<IMigrator>().MigrateAsync("AddOutbox");
            await using var conn = new NpgsqlConnection(cs);
            await conn.OpenAsync();
            await using var insert = new NpgsqlCommand($$"""
                INSERT INTO asp_net_users (id, user_name, email, email_confirmed, phone_number_confirmed, two_factor_enabled, lockout_enabled, access_failed_count) VALUES
                ('{{ann}}', 'ann@example.com', 'ann@example.com', true, false, false, true, 0),
                ('{{ben}}', 'ben@example.com', 'ben@example.com', true, false, false, true, 0);
                INSERT INTO form_types (id, title, form_json, owner_id, created_at, updated_at) VALUES
                ('{{Guid.NewGuid()}}', 'Ann 1', '{}', '{{ann}}', now(), now()),
                ('{{Guid.NewGuid()}}', 'Ann 2', '{}', '{{ann}}', now(), now()),
                ('{{Guid.NewGuid()}}', 'Ben', '{}', '{{ben}}', now(), now()),
                ('{{Guid.NewGuid()}}', 'Nobody', '{}', NULL, now(), now());
                INSERT INTO battery_types (id, title, form_type_ids, owner_id, created_at, updated_at) VALUES
                ('{{Guid.NewGuid()}}', 'Ben', '{}', '{{ben}}', now(), now());
                """, conn);
            await insert.ExecuteNonQueryAsync();
            await Database.MigrateAsync(db);
        }

        await using var check = Fx.NewDb(cs);
        Assert.Equal(["ann@example.com", "ben@example.com"], await check.Tenants.OrderBy(x => x.Name).Select(x => x.Name).ToListAsync());
        async Task<List<string>> TypesOf(string email)
        {
            var tenant = (await check.Users.SingleAsync(x => x.Email == email)).TenantId;
            return await check.FormTypes.Where(x => x.TenantId == tenant).Select(x => "form:" + x.Title)
                .Concat(check.BatteryTypes.Where(x => x.TenantId == tenant).Select(x => "battery:" + x.Title))
                .OrderBy(x => x).ToListAsync();
        }
        Assert.Equal(["form:Ann 1", "form:Ann 2"], await TypesOf("ann@example.com"));
        Assert.Equal(["battery:Ben", "form:Ben"], await TypesOf("ben@example.com"));
        Assert.Equal("Nobody", (await check.FormTypes.SingleAsync(x => x.TenantId == null)).Title);

        // And back: the old foreign key to the user accepts every row again.
        await check.GetService<IMigrator>().MigrateAsync("AddOutbox");
        Assert.Equal(["Ann 1", "Ann 2"], await QueryAsync(cs, $"SELECT title::text FROM form_types WHERE owner_id = '{ann}' ORDER BY 1"));
    }

    [SingleDatabaseFact]
    public async Task Deleting_a_user_keeps_the_types_and_a_tenant_in_use_cannot_be_deleted()
    {
        await SignedInClient("leaver@example.com");
        await using var db = Fx.NewDb();
        var tenant = (await db.Users.SingleAsync(x => x.Email == "leaver@example.com")).TenantId;
        var type = NewType();
        type.TenantId = tenant;
        await Seed(type);

        await Assert.ThrowsAsync<PostgresException>(() => db.Tenants.Where(x => x.Id == tenant).ExecuteDeleteAsync());
        await db.Users.Where(x => x.TenantId == tenant).ExecuteDeleteAsync();
        Assert.Equal(tenant, (await db.FormTypes.SingleAsync()).TenantId);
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
