using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using FormBuilder.AuthApi;
using FormBuilder.FormApi.Data;

namespace FormBuilder.Tests;

// Creating, connecting to and migrating the database of each tenant. Every test has its own catalog.
public class TenantDatabaseTests(PostgresFixture fx) : ApiTest(fx)
{
    // From the assembly, so a new tenant migration does not change these tests.
    private static readonly long TenantMigrations =
        new TenantDbContextDesignFactory().CreateDbContext([]).Database.GetMigrations().LongCount();

    private async Task<string> NewCatalog(string name)
    {
        var cs = await Fx.CreateDatabaseAsync(name);
        await using var db = CatalogAt(cs);
        await db.Database.MigrateAsync();
        return cs;
    }

    private static RegistryDbContext CatalogAt(string cs) =>
        new(new DbContextOptionsBuilder<RegistryDbContext>().UseNpgsql(cs).Options);

    private ApiHosts Instance(string catalog) =>
        Fx.Hosts.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", catalog));

    // On both sides, as after a first request.
    private async Task<Guid> AddTenant(string catalog, DateTime? provisionedAt = null)
    {
        var tenant = new RegisteredTenant { Id = Guid.CreateVersion7(), ProvisionedAt = provisionedAt };
        await using (var db = CatalogAt(catalog))
        {
            db.Add(tenant);
            await db.SaveChangesAsync();
        }
        await using var auth = AuthDb();
        auth.Add(new Tenant { Id = tenant.Id, Name = "Acme" });
        await auth.SaveChangesAsync();
        return tenant.Id;
    }

    private string At(Guid tenant) =>
        new NpgsqlConnectionStringBuilder(Fx.ConnectionString) { Database = Database.TenantName(tenant) }.ConnectionString;

    private static async Task<T> Scalar<T>(string cs, string sql)
    {
        await using var conn = new NpgsqlConnection(cs);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    private Task<long> Databases(Guid tenant) =>
        Scalar<long>(Fx.ConnectionString, $"SELECT count(*) FROM pg_database WHERE datname = '{Database.TenantName(tenant)}'");

    private static Task<long> Titles(string cs, string title) =>
        Scalar<long>(cs, $"SELECT count(*) FROM form_types WHERE title = '{title}'");

    // What another instance holds while it creates the database.
    private static async Task<NpgsqlConnection> Lock(string catalog, Guid tenant)
    {
        var conn = new NpgsqlConnection(catalog);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"SELECT pg_advisory_lock(hashtextextended('{tenant}', 0))", conn);
        await cmd.ExecuteNonQueryAsync();
        return conn;
    }

    private static async Task<HttpResponseMessage> WhenReady(Func<Task<HttpResponseMessage>> send)
    {
        for (var i = 0; i < 300; i++)
        {
            var r = await send();
            if ((int)r.StatusCode != 503) return r;
            await Task.Delay(50);
        }
        throw new TimeoutException("The database was not ready after 15 s.");
    }

    private static async Task<Guid> TenantOf(HttpClient client) => (Guid)(await Body(await client.GetAsync("/api/auth/me")))["tenantId"]!;

    [Fact]
    public void A_tenant_database_is_named_by_the_id_and_has_a_small_pool()
    {
        var id = new Guid("0b0e0000-0000-7000-8000-00000000000f");
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection([new("ConnectionStrings:Default", "Host=db;Database=form_builder_catalog;Username=u;Password=p")]).Build();

        var cs = new NpgsqlConnectionStringBuilder(Database.TenantConnectionString(config, id));

        Assert.Equal("tenant_0b0e0000000070008000" + "00000000000f", cs.Database);
        Assert.Equal(("db", "u", "p", 5, 10), (cs.Host, cs.Username, cs.Password, cs.MaxPoolSize, cs.ConnectionIdleLifetime));
    }

    [Fact]
    public async Task Two_new_tenants_create_their_first_form_type_in_their_own_databases()
    {
        await using var api = Instance(await NewCatalog("catalog_two"));
        var tenants = new List<(HttpClient Client, Guid Id, string Title)>();
        foreach (var name in new[] { "ann", "ben" })
        {
            var client = api.CreateClient();
            Assert.Equal(200, (int)(await Register(client, $"{name}@example.com")).StatusCode);
            Assert.Equal(200, (int)(await LogIn(client, $"{name}@example.com")).StatusCode);
            var created = await WhenReady(() => client.PostAsJsonAsync("/api/form-types", new { title = name }));
            Assert.Equal(201, (int)created.StatusCode);
            tenants.Add((client, await TenantOf(client), name));
        }

        foreach (var (client, id, title) in tenants)
        {
            Assert.Equal([title], (await Rows(await client.GetAsync("/api/form-types"))).Select(x => (string?)x!["title"]));
            Assert.Equal(1, await Titles(At(id), title));
            Assert.Equal(1, await Scalar<long>(At(id), "SELECT count(*) FROM form_types"));
            // The public page reads the database of the tenant in the URL, also for the other one.
            foreach (var reader in new[] { api.CreateClient(), tenants[0].Client, tenants[1].Client })
                Assert.Equal([title], (await Body(await reader.GetAsync($"/api/tenants/{id}/form-types/options"))).AsArray().Select(x => (string?)x!["title"]));
        }
    }

    // The handler of a command takes the TenantDbContext, not the endpoint. Without the dispatcher
    // in UsesTenantDatabase, the first write of a new tenant would reach a missing database (500).
    [Fact]
    public async Task A_command_endpoint_answers_503_until_the_new_tenant_has_its_database()
    {
        await using var api = Instance(await NewCatalog("catalog_command"));
        var client = api.CreateClient();
        Assert.Equal(200, (int)(await Register(client, "cat@example.com")).StatusCode);
        Assert.Equal(200, (int)(await LogIn(client, "cat@example.com")).StatusCode);

        await AssertProblem(await client.PostAsJsonAsync("/api/battery-types", new { title = "First" }), 503,
            "The organisation is being set up. Try again in a few seconds.");
        Assert.Equal(201, (int)(await WhenReady(() => client.PostAsJsonAsync("/api/battery-types", new { title = "First" }))).StatusCode);
    }

    [Fact]
    public async Task Two_first_requests_of_a_new_tenant_at_once_register_it_and_create_its_database_once()
    {
        var catalog = await NewCatalog("catalog_first");
        await using var first = Instance(catalog);
        await using var second = Instance(catalog);
        var signUp = first.CreateClient(new() { HandleCookies = false });
        Assert.Equal(200, (int)(await Register(signUp, "ann@example.com")).StatusCode);
        var cookie = (await LogIn(signUp, "ann@example.com")).Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        var clients = new[] { first, second }.Select(api => PostgresFixture.SessionClient(api, cookie)).ToArray();
        var id = await TenantOf(clients[0]);

        // A registration alone tells the form side nothing, so the public page does not exist yet.
        await using (var db = CatalogAt(catalog)) Assert.False(await db.Tenants.AnyAsync());
        Assert.Equal(404, (int)(await first.CreateClient().GetAsync($"/api/tenants/{id}/forms")).StatusCode);

        var answers = await Task.WhenAll(clients.SelectMany(c => new[] { c, c }).Select(c => c.GetAsync("/api/form-types")));
        Assert.All(answers, r => Assert.True((int)r.StatusCode is 200 or 503, $"{(int)r.StatusCode}"));
        foreach (var client in clients)
            Assert.Equal(200, (int)(await WhenReady(() => client.GetAsync("/api/form-types"))).StatusCode);

        await using (var db = CatalogAt(catalog))
        {
            var row = await db.Tenants.SingleAsync();
            Assert.Equal(id, row.Id);
            Assert.NotNull(row.ProvisionedAt);
        }
        Assert.Equal(1, await Databases(id));
        Assert.Equal(TenantMigrations, await Scalar<long>(At(id), "SELECT count(*) FROM \"__EFMigrationsHistory\""));
        Assert.Equal(200, (int)(await first.CreateClient().GetAsync($"/api/tenants/{id}/forms")).StatusCode);
    }

    [Fact]
    public async Task Until_the_database_is_ready_the_session_works_and_the_rest_answers_503()
    {
        var catalog = await NewCatalog("catalog_wait");
        var id = await AddTenant(catalog);
        await using var other = await Lock(catalog, id);
        await using var api = Instance(catalog);
        using (var scope = api.Auth.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<AppUser>>();
            Assert.True((await users.CreateAsync(new AppUser { TenantId = id, UserName = "ann@example.com", Email = "ann@example.com" }, Password)).Succeeded);
        }
        var client = api.CreateClient();
        Assert.Equal(200, (int)(await LogIn(client, "ann@example.com")).StatusCode);

        foreach (var url in new[] { "/api/auth/me", "/api/auth/tenant", "/api/health", "/api/public/forms" })
            Assert.Equal(200, (int)(await client.GetAsync(url)).StatusCode);
        Assert.Equal(404, (int)(await client.GetAsync("/api/nothing-here")).StatusCode);
        var refused = await client.PostAsJsonAsync("/api/form-types", new { title = "Early" });
        await AssertProblem(refused, 503, "The organisation is being set up. Try again in a few seconds.");
        Assert.Equal("/problems/setting-up", (string?)(await Body(refused))["type"]);
        // A controller action, whose MethodInfo is not in the endpoint metadata.
        var action = await client.GetAsync("/api/battery-types");
        await AssertProblem(action, 503, "The organisation is being set up. Try again in a few seconds.");
        Assert.Equal("/problems/setting-up", (string?)(await Body(action))["type"]);

        // Every endpoint that reads the tenant's data, in the app and on the public page.
        var checkedEndpoints = 0;
        foreach (var e in api.Form.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var path = Routes.PathOf(e);
            if (!new[] { "/api/form", "/api/batter", "/api/tenants/{tenant:guid}/" }.Any(path.StartsWith)) continue;
            // The routes before issue #31 Phase 3 answer 410 and read nothing.
            if (path.EndsWith("/events") || path.EndsWith("/events/stream")) continue;
            var method = e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Single();
            path = path.Replace("{tenant:guid}", id.ToString()).Replace("{id:guid}", Guid.NewGuid().ToString()).Replace("{token:guid}", Guid.NewGuid().ToString());
            var r = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
            Assert.True(503 == (int)r.StatusCode, $"{method} {path} answered {(int)r.StatusCode}");
            checkedEndpoints++;
        }
        Assert.Equal(41, checkedEndpoints);
        Assert.Equal(0, await Databases(id));

        await other.CloseAsync();
        NpgsqlConnection.ClearPool(other);
        Assert.Equal(201, (int)(await WhenReady(() => client.PostAsJsonAsync("/api/form-types", new { title = "Ready" }))).StatusCode);
    }

    [Fact]
    public async Task A_database_that_cannot_be_created_is_tried_again()
    {
        var catalog = await NewCatalog("catalog_retry");
        var id = await AddTenant(catalog);
        // A table in the way stops the migration, like a server that fails halfway.
        var cs = await Fx.CreateDatabaseAsync(Database.TenantName(id));
        await Scalar<long>(cs, "CREATE TABLE forms (id int); SELECT 0::bigint");
        await using var api = Instance(catalog);
        var provisioner = api.Form.Services.GetRequiredService<TenantProvisioner>();
        var client = api.CreateClient();

        await Assert.ThrowsAsync<PostgresException>(() => provisioner.ProvisionAsync(id));
        Assert.Equal(503, (int)(await client.GetAsync($"/api/tenants/{id}/forms")).StatusCode);

        await Scalar<long>(cs, "DROP TABLE forms; SELECT 0::bigint");
        provisioner.Wake();

        Assert.Equal(200, (int)(await WhenReady(() => client.GetAsync($"/api/tenants/{id}/forms"))).StatusCode);
    }

    [Fact]
    public async Task Two_instances_create_a_database_once()
    {
        var catalog = await NewCatalog("catalog_instances");
        var ids = new List<Guid>();
        for (var i = 0; i < 3; i++) ids.Add(await AddTenant(catalog));
        await using var first = Instance(catalog);
        await using var second = Instance(catalog);
        TenantProvisioner[] provisioners =
            [first.Form.Services.GetRequiredService<TenantProvisioner>(), second.Form.Services.GetRequiredService<TenantProvisioner>()];

        // Beside the background loop of each instance.
        await Task.WhenAll(ids.SelectMany(id => provisioners.Select(p => p.ProvisionAsync(id))));

        foreach (var id in ids)
        {
            Assert.Equal(1, await Databases(id));
            Assert.Equal(TenantMigrations, await Scalar<long>(At(id), "SELECT count(*) FROM \"__EFMigrationsHistory\""));
        }
        await using var db = CatalogAt(catalog);
        Assert.True(await db.Tenants.AllAsync(x => x.ProvisionedAt != null));
    }

    [Fact]
    public async Task Migrate_reports_each_tenant_and_one_that_fails_does_not_stop_the_others()
    {
        var catalog = await Fx.CreateDatabaseAsync("catalog_migrate");
        // The command creates the catalog too.
        await using var api = Instance(catalog);
        var output = new StringWriter();
        Assert.Equal(0, await FormApi.Cli.RunAsync(["migrate"], api.Form.Services, TextReader.Null, output));
        Assert.Equal("catalog: 2 migrations applied", output.ToString().Trim().ReplaceLineEndings("\n"));

        var ready = await AddTenant(catalog);
        await api.Form.Services.GetRequiredService<TenantProvisioner>().ProvisionAsync(ready);
        var lost = await AddTenant(catalog, DateTime.UtcNow);
        var behind = await AddTenant(catalog, DateTime.UtcNow);
        await Fx.CreateDatabaseAsync(Database.TenantName(behind));
        output.GetStringBuilder().Clear();

        Assert.Equal(1, await FormApi.Cli.RunAsync(["migrate"], api.Form.Services, TextReader.Null, output));

        Assert.Equal(
            [
                "catalog: up to date",
                $"{Database.TenantName(ready)}: up to date",
                $"{Database.TenantName(lost)}: FAILED: The database does not exist. Restore it from a backup.",
                $"{Database.TenantName(behind)}: {TenantMigrations} migrations applied",
                "1 of 3 tenant databases failed.",
            ], output.ToString().Trim().ReplaceLineEndings("\n").Split('\n'));
        Assert.Equal(0, await Databases(lost));
        Assert.Equal(0, await Titles(At(behind), "any"));
    }

    [Fact]
    public async Task Migrate_creates_the_database_of_a_tenant_that_has_none()
    {
        var catalog = await NewCatalog("catalog_migrate_new");
        var id = await AddTenant(catalog);
        await using var api = Instance(catalog);
        var output = new StringWriter();

        Assert.Equal(0, await FormApi.Cli.RunAsync(["migrate"], api.Form.Services, TextReader.Null, output));

        Assert.Equal(1, await Databases(id));
        await using var db = CatalogAt(catalog);
        Assert.NotNull((await db.Tenants.SingleAsync()).ProvisionedAt);
    }

    [Fact]
    public async Task The_first_request_of_a_user_from_create_user_makes_the_database()
    {
        var catalog = await NewCatalog("catalog_cli");
        await using var api = Instance(catalog);
        var output = new StringWriter();

        Assert.Equal(0, await AuthApi.Cli.RunAsync(["create-user", "ann@example.com"], api.Auth.Services, new StringReader(Password), output));
        Assert.Equal(0, await AuthApi.Cli.RunAsync(["create-user", "bea@example.com", "ann@example.com"], api.Auth.Services, new StringReader(Password), output));

        Assert.Equal("Created ann@example.com.\nCreated bea@example.com in the tenant of ann@example.com.", output.ToString().Trim().ReplaceLineEndings("\n"));
        var client = api.CreateClient();
        await LogIn(client, "bea@example.com");
        Assert.Equal(200, (int)(await WhenReady(() => client.GetAsync("/api/form-types"))).StatusCode);
    }
}
