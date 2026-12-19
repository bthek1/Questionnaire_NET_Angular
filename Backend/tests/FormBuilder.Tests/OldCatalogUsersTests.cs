using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using FormBuilder.AuthApi;
using FormBuilder.FormApi.Data;

namespace FormBuilder.Tests;

// The catalog without its old copy of the users (issue #23, phase 5), and the guard that keeps an
// installation that never copied them from losing them.
public class OldCatalogUsersTests(PostgresFixture fx) : ApiTest(fx)
{
    private static readonly Guid TenantId = new("5b1e0000-0000-7000-8000-000000000001");
    private static readonly Guid UserId = new("5b1e0000-0000-7000-8000-000000000002");
    private static readonly Guid Token = new("5b1e0000-0000-7000-8000-000000000003");

    // A catalog at its first migration, as before phase 2, with a user, a tenant and an old link.
    private async Task<string> OldCatalog(string name)
    {
        var cs = await Fx.CreateDatabaseAsync(name);
        await using var db = CatalogAt(cs);
        await db.GetService<IMigrator>().MigrateAsync("20261213100234_Initial");
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO tenants (id, name, created_at, updated_at) VALUES ({TenantId}, 'Acme', now(), now());
            INSERT INTO asp_net_users (id, tenant_id, email_confirmed, phone_number_confirmed, two_factor_enabled, lockout_enabled, access_failed_count)
                VALUES ({UserId}, {TenantId}, true, false, false, false, 0);
            INSERT INTO old_share_links (token, tenant_id, kind) VALUES ({Token}, {TenantId}, 'form');
            """);
        return cs;
    }

    private static RegistryDbContext CatalogAt(string cs) => new(new DbContextOptionsBuilder<RegistryDbContext>().UseNpgsql(cs).Options);

    private static AuthDbContext AuthAt(string cs) => new(new DbContextOptionsBuilder<AuthDbContext>().UseNpgsql(cs).Options);

    private ApiHosts Instance(string catalog, string auth) => Fx.Hosts.WithWebHostBuilder(b => b
        .UseSetting("ConnectionStrings:Default", catalog)
        .UseSetting("ConnectionStrings:Auth", auth));

    [Fact]
    public async Task The_catalog_keeps_its_tenants_and_old_links_and_loses_the_users()
    {
        var catalog = await OldCatalog("old_catalog_upgrade");

        await using (var db = CatalogAt(catalog)) await db.Database.MigrateAsync();

        await using var after = CatalogAt(catalog);
        Assert.Equal(TenantId, (await after.Tenants.SingleAsync()).Id);
        Assert.Equal(TenantId, (await after.OldShareLinks.SingleAsync(x => x.Token == Token)).TenantId);
        var users = await after.Database.SqlQuery<string?>($"SELECT to_regclass('asp_net_users')::text AS \"Value\"").SingleAsync();
        Assert.Null(users);
    }

    [Fact]
    public async Task AuthApi_migrate_stops_while_the_users_are_only_in_the_catalog()
    {
        var catalog = await OldCatalog("old_catalog_guard");
        var auth = await Fx.CreateDatabaseAsync("old_catalog_guard_auth");
        await using var api = Instance(catalog, auth);
        var output = new StringWriter();

        Assert.Equal(1, await AuthApi.Cli.RunAsync(["migrate"], api.Auth.Services, TextReader.Null, output));
        Assert.EndsWith(
            "The users are still only in the catalog. Copy them first with `just net-split-auth` of commit a6b5328 (issue #23).",
            output.ToString().Trim());
        Assert.False(await OldCatalogUsers.NotCopiedAsync(catalog, Fx.AuthConnectionString), "the auth database has users");
    }

    [Fact]
    public async Task A_migrated_catalog_or_none_is_not_a_missing_copy()
    {
        var catalog = await Fx.CreateDatabaseAsync("old_catalog_new");
        await using (var db = CatalogAt(catalog)) await db.Database.MigrateAsync();
        var auth = await Fx.CreateDatabaseAsync("old_catalog_new_auth");
        await using (var db = AuthAt(auth)) await db.Database.MigrateAsync();

        Assert.False(await OldCatalogUsers.NotCopiedAsync(catalog, auth));
        Assert.False(await OldCatalogUsers.NotCopiedAsync(catalog.Replace("old_catalog_new", "no_such_catalog"), auth));
    }
}
