using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

// `split-tenants`: one filled database to a catalog and a database for each tenant.
public class TenantSplitTests(PostgresFixture fx) : ApiTest(fx)
{
    private sealed record Filled(string Name, string ConnectionString, List<Guid> Tenants, List<string> Cookies, List<Form> Forms, List<Battery> Batteries);

    private static string Email(int tenant) => $"user{tenant}@example.com";

    private string At(string database) => new NpgsqlConnectionStringBuilder(Fx.ConnectionString) { Database = database }.ConnectionString;

    private WebApplicationFactory<Program> Instance(string database, bool split) =>
        Fx.Factory.WithWebHostBuilder(b => b
            .UseSetting("ConnectionStrings:Default", At(database))
            .UseSetting(Database.SplitDatabases, split.ToString()));

    private static async Task<T> Scalar<T>(string cs, string sql)
    {
        await using var conn = new NpgsqlConnection(cs);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    private static Task Run(string cs, string sql) => Scalar<int>(cs, $"{sql}; SELECT 0");

    // Three tenants, each with a session, a public and a private type, a battery, a form made by a
    // visitor and a submitted one with a log.
    private async Task<Filled> Fill(string name)
    {
        var filled = new Filled(name, await Fx.CreateDatabaseAsync(name), [], [], [], []);
        await using (var db = Fx.NewDb(filled.ConnectionString)) await Database.MigrateAsync(db);
        await using var api = Instance(name, split: false);
        for (var i = 0; i < 3; i++)
        {
            var client = api.CreateClient(new() { HandleCookies = false });
            Assert.Equal(200, (int)(await Register(client, Email(i))).StatusCode);
            var cookie = (await LogIn(client, Email(i))).Headers.GetValues("Set-Cookie").First().Split(';')[0];
            client.DefaultRequestHeaders.Add("Cookie", cookie);
            var tenant = (Guid)(await Body(await client.GetAsync("/api/auth/me")))["tenantId"]!;

            var type = NewType($"Public {i}");
            var secret = NewType($"Private {i}", """{"pages": [], "title": "é \"quoted\" \\ back\tslash", "n": 1.50}""");
            secret.IsPublic = false;
            (type.TenantId, secret.TenantId) = (tenant, tenant);
            var batteryType = new BatteryType { Title = "Battery", FormTypeIds = [type.Id, secret.Id], TenantId = tenant };
            var battery = new Battery { BatteryTypeId = batteryType.Id, Name = "Cohort" };
            var form = new Form { FormTypeId = type.Id, Name = "By a visitor", CreatedByVisitor = true };
            await using (var db = new TenantDbContext(new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql(filled.ConnectionString).Options))
            {
                db.AddRange(type, secret, batteryType, battery, form,
                    new Form { FormTypeId = secret.Id, BatteryId = battery.Id, BatteryOrder = 0 });
                await db.SaveChangesAsync();
            }
            Assert.Equal(204, (int)(await Append(client, tenant, form.ShareToken, 0)).StatusCode);
            var submitted = new Form { FormTypeId = type.Id, Name = "Submitted" };
            await using (var db = new TenantDbContext(new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql(filled.ConnectionString).Options))
            {
                db.Add(submitted);
                await db.SaveChangesAsync();
            }
            Assert.Equal(200, (int)(await client.PatchAsJsonAsync($"/api/tenants/{tenant}/forms/by-token/{submitted.ShareToken}/submit",
                new { answers = new { q1 = $"answer {i}" } })).StatusCode);

            filled.Tenants.Add(tenant);
            filled.Cookies.Add(cookie);
            filled.Forms.Add(form);
            filled.Batteries.Add(battery);
        }
        return filled;
    }

    private static Task<HttpResponseMessage> Append(HttpClient client, Guid tenant, Guid token, int seq) =>
        client.PostAsJsonAsync($"/api/tenants/{tenant}/forms/by-token/{token}/events", new
        {
            events = new[] { new { seq, type = "value_changed", at = "2026-01-01T00:00:00Z", payload = new { name = "q1", value = seq } } },
        });

    private async Task<(int Code, string Output)> Split(string source, string catalog, bool split = true)
    {
        // Pooled connections of this process to the source look like an API that still runs.
        NpgsqlConnection.ClearAllPools();
        await using var api = Instance(catalog, split);
        var output = new StringWriter();
        var code = await Cli.RunAsync(["split-tenants", source], api.Services, TextReader.Null, output) ?? -1;
        return (code, output.ToString());
    }

    private static Task<string> Fingerprint(string cs) => Scalar<string>(cs, """
        SELECT string_agg(md5(x::text), ',') FROM (
            SELECT query_to_xml('SELECT * FROM ' || quote_ident(table_name) || ' ORDER BY 1', true, false, '')::text AS x
            FROM information_schema.tables WHERE table_schema = 'public' ORDER BY table_name) t
        """);

    [Fact]
    public async Task Every_tenant_keeps_its_rows_session_and_links_in_its_own_database()
    {
        var source = await Fill("split_source_all");
        var before = await Fingerprint(source.ConnectionString);

        var (code, output) = await Split(source.Name, "split_catalog_all");

        Assert.True(code == 0, output);
        Assert.EndsWith("0 differences.", output.Trim());
        Assert.Equal(3 * 5 + 8, output.Split('\n').Count(x => x.Contains("copied, same checksum")));
        Assert.Equal(before, await Fingerprint(source.ConnectionString));

        await using var api = Instance("split_catalog_all", split: true);
        for (var i = 0; i < 3; i++)
        {
            var (tenant, form) = (source.Tenants[i], source.Forms[i]);
            // The cookie from before the copy.
            var client = api.CreateClient(new() { HandleCookies = false });
            client.DefaultRequestHeaders.Add("Cookie", source.Cookies[i]);
            Assert.Equal([$"Private {i}", $"Public {i}"], (await Rows(await client.GetAsync("/api/form-types?sort=title"))).Select(x => (string?)x!["title"]));
            Assert.Equal(3, (int)(await Body(await client.GetAsync("/api/forms")))["total"]!);
            Assert.Equal(3, await Scalar<long>(At(Database.TenantName(tenant)), "SELECT count(*) FROM forms"));

            var visitor = api.CreateClient();
            foreach (var token in new[] { form.ShareToken, source.Batteries[i].ShareToken })
            {
                var link = await (token == form.ShareToken ? visitor : client).GetAsync($"/api/share-links/{token}");
                Assert.Equal(200, (int)link.StatusCode);
                Assert.Equal(tenant, (Guid)(await Body(link))["tenantId"]!);
            }
            // A new event gets an id after the copied ones.
            Assert.Equal(204, (int)(await Append(visitor, tenant, form.ShareToken, 1)).StatusCode);
        }
        // A new user and a new key do not collide either.
        Assert.Equal(200, (int)(await Register(api.CreateClient(), "new@example.com")).StatusCode);
        Assert.Equal(9, await Scalar<long>(At("split_catalog_all"), "SELECT count(*) FROM old_share_links WHERE kind = 'form'"));
        Assert.Equal(3, await Scalar<long>(At("split_catalog_all"), "SELECT count(*) FROM old_share_links WHERE kind = 'battery'"));
    }

    [Fact]
    public async Task A_second_run_changes_nothing_and_never_overwrites_new_data()
    {
        var source = await Fill("split_source_again");
        Assert.Equal(0, (await Split(source.Name, "split_catalog_again")).Code);
        var tenant = At(Database.TenantName(source.Tenants[1]));
        var before = await Fingerprint(tenant);

        var (code, output) = await Split(source.Name, "split_catalog_again");
        Assert.True(code == 0, output);
        Assert.DoesNotContain("copied, ", output);
        Assert.Equal(before, await Fingerprint(tenant));

        await Run(tenant, "UPDATE forms SET name = 'Changed after the switch' WHERE created_by_visitor");
        (code, output) = await Split(source.Name, "split_catalog_again");

        Assert.Equal(1, code);
        Assert.Single(output.Split('\n'), x => x.Contains("DIFFERENT"));
        Assert.Contains($"{Database.TenantName(source.Tenants[1])} has other data than the source, and was not changed.", output);
        Assert.Contains("1 databases failed.", output);
        Assert.Equal(1, await Scalar<long>(tenant, "SELECT count(*) FROM forms WHERE name = 'Changed after the switch'"));
    }

    [Fact]
    public async Task A_row_changed_on_the_way_is_not_committed()
    {
        var source = await Fill("split_source_change");
        // The same number of rows, so only the checksum can tell.
        var name = Database.TenantName(source.Tenants[0]);
        await Fx.CreateDatabaseAsync(name);
        await using (var db = new TenantDbContext(new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql(At(name)).Options)) await db.Database.MigrateAsync();
        await Run(At(name), """
            CREATE FUNCTION spoil() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN NEW.name := NEW.name || ' '; RETURN NEW; END $$;
            CREATE TRIGGER spoil BEFORE INSERT ON forms FOR EACH ROW EXECUTE FUNCTION spoil()
            """);

        var (code, output) = await Split(source.Name, "split_catalog_change");

        Assert.Equal(1, code);
        Assert.Matches($@"{name}\s+forms\s+3\s+3\s+DIFFERENT", output);
        Assert.Equal(0, await Scalar<long>(At(name), "SELECT count(*) FROM form_types"));
    }

    [Fact]
    public async Task After_a_failure_no_tenant_can_be_used_and_the_next_run_finishes()
    {
        var source = await Fill("split_source_fail");
        var name = Database.TenantName(source.Tenants[1]);
        await Run(await Fx.CreateDatabaseAsync(name), "CREATE TABLE forms (id int)");
        await Fx.CreateDatabaseAsync("split_catalog_fail");

        var (code, output) = await Split(source.Name, "split_catalog_fail");

        Assert.Equal(1, code);
        Assert.Contains($"{name} FAILED: ", output);
        // The one after it was still copied.
        Assert.Equal(3, await Scalar<long>(At(Database.TenantName(source.Tenants[2])), "SELECT count(*) FROM forms"));
        Assert.Equal(0, await Scalar<long>(At("split_catalog_fail"), "SELECT count(*) FROM information_schema.tables WHERE table_name = 'tenants'"));

        await Run(At(name), "DROP TABLE forms");
        (code, output) = await Split(source.Name, "split_catalog_fail");
        Assert.True(code == 0, output);
        Assert.Equal(3, await Scalar<long>(At("split_catalog_fail"), "SELECT count(*) FROM tenants WHERE provisioned_at IS NOT NULL"));
    }

    [Fact]
    public async Task It_replaces_the_key_of_an_api_that_ran_on_the_empty_catalog()
    {
        var source = await Fill("split_source_key");
        var catalog = await Fx.CreateDatabaseAsync("split_catalog_key");
        await using (var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(catalog).Options)) await db.Database.MigrateAsync();
        await Run(catalog, "INSERT INTO data_protection_keys (friendly_name, xml) VALUES ('stale', '<key/>')");

        var (code, output) = await Split(source.Name, "split_catalog_key");

        Assert.True(code == 0, output);
        Assert.Equal(0, await Scalar<long>(catalog, "SELECT count(*) FROM data_protection_keys WHERE friendly_name = 'stale'"));
    }

    [Fact]
    public async Task It_copies_nothing_while_rows_could_be_lost_and_says_how_to_fix_it()
    {
        var source = await Fill("split_source_stop");
        var (first, second) = (source.Tenants[0], source.Tenants[1]);
        await Run(source.ConnectionString, $"""
            UPDATE form_types SET tenant_id = NULL WHERE tenant_id = '{first}' AND NOT is_public;
            INSERT INTO outbox_messages (id, type, payload_json, created_at) VALUES (gen_random_uuid(), 'form.submitted', '{"{}"}', now());
            UPDATE forms SET battery_id = (SELECT b.id FROM batteries b JOIN battery_types t ON t.id = b.battery_type_id WHERE t.tenant_id = '{second}')
            WHERE id = '{source.Forms[0].Id}'
            """);

        await using (var busy = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(source.ConnectionString) { Pooling = false }.ConnectionString))
        {
            await busy.OpenAsync();
            var (code, output) = await Split(source.Name, "split_catalog_stop");

            Assert.Equal(1, code);
            Assert.Contains("has 1 other open connections. Stop the API", output);
            Assert.Contains("1 form types and 0 battery types have no owner", output);
            Assert.Contains("1 outbox messages are not published. Run the API with RABBITMQ_URL", output);
            Assert.Contains("1 forms are in a battery of another tenant", output);
            Assert.EndsWith("Nothing was copied.", output.Trim());
        }
        Assert.Equal(0, await Scalar<long>(Fx.ConnectionString,
            $"SELECT count(*) FROM pg_database WHERE datname IN ('split_catalog_stop', '{Database.TenantName(first)}')"));
    }

    [Fact]
    public async Task It_refuses_a_wrong_setting_and_a_source_that_cannot_be_copied()
    {
        await Fx.CreateDatabaseAsync("split_source_empty");
        Assert.Contains("is not on the latest schema.", (await Split("split_source_empty", "split_catalog_x")).Output);
        Assert.Contains("is both the source and the catalog.", (await Split("split_source_empty", "split_source_empty")).Output);
        Assert.Contains("Cannot read the source: database \"split_nowhere\" does not exist", (await Split("split_nowhere", "split_catalog_x")).Output);
        var off = await Split("split_source_empty", "split_catalog_x", split: false);
        Assert.Equal((1, "Run this with Tenancy:SplitDatabases on: it copies to the databases that the setting uses."), (off.Code, off.Output.Trim()));
    }

    [Fact]
    public async Task Migrate_stops_while_the_data_waits_in_the_one_database()
    {
        await Fx.CreateDatabaseAsync(Database.CatalogName);
        var source = await Fill(Database.OneName);
        async Task<(int?, string)> Migrate()
        {
            await using var api = Instance(Database.CatalogName, split: true);
            var output = new StringWriter();
            return (await Cli.RunAsync(["migrate"], api.Services, TextReader.Null, output), output.ToString());
        }

        var (code, output) = await Migrate();
        Assert.Equal(1, code);
        Assert.Contains("The data is still in questionnaire_db. Run `just net-split-tenants`", output);

        Assert.Equal(0, (await Split(source.Name, Database.CatalogName)).Code);
        (code, output) = await Migrate();
        Assert.True(code == 0, output);

        // A new installation: compose makes the old name empty, or it is not there.
        await Fx.CreateDatabaseAsync(Database.CatalogName);
        await Fx.CreateDatabaseAsync(Database.OneName);
        Assert.Equal(0, (await Migrate()).Item1);
    }
}
