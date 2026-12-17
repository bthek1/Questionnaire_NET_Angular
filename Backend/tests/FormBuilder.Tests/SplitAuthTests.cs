using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using FormBuilder.AuthApi;
using FormBuilder.FormApi.Data;

namespace FormBuilder.Tests;

// `split-auth`: the users, tenants and keys from the catalog to the auth database (issue #23, phase 2).
public class SplitAuthTests(PostgresFixture fx) : ApiTest(fx)
{
    private static readonly Guid TenantId = new("5b1e0000-0000-7000-8000-000000000001");
    private static readonly Guid UserId = new("5b1e0000-0000-7000-8000-000000000002");
    private const string Email = "ann@example.com";

    // A catalog as before the split, and an empty auth database.
    private async Task<(string Catalog, string Auth)> Databases(string name)
    {
        var catalog = await Fx.CreateDatabaseAsync($"{name}_catalog");
        await using (var db = CatalogAt(catalog))
        {
            await db.Database.MigrateAsync();
            // Without its database, which migrate then creates.
            db.Add(new CatalogTenant { Id = TenantId, Name = "Acme" });
            var user = new CatalogUser
            {
                Id = UserId, TenantId = TenantId, UserName = Email, NormalizedUserName = Email.ToUpperInvariant(),
                Email = Email, NormalizedEmail = Email.ToUpperInvariant(), EmailConfirmed = true,
                SecurityStamp = Guid.NewGuid().ToString(), ConcurrencyStamp = Guid.NewGuid().ToString(),
            };
            user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(new AppUser(), Password);
            db.Add(user);
            db.Add(new CatalogUserClaim { UserId = UserId, ClaimType = "note", ClaimValue = "x" });
            db.Add(new CatalogUserLogin { UserId = UserId, LoginProvider = "p", ProviderKey = "k" });
            db.Add(new CatalogUserToken { UserId = UserId, LoginProvider = "p", Name = "n", Value = "v" });
            db.AddRange(new CatalogDataProtectionKey { FriendlyName = "one", Xml = "<key/>" }, new CatalogDataProtectionKey { FriendlyName = "two", Xml = "<key/>" });
            db.Add(new CatalogProcessedMessage { MessageId = Guid.NewGuid(), ProcessedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var auth = await Fx.CreateDatabaseAsync($"{name}_auth");
        await using (var db = AuthAt(auth)) await db.Database.MigrateAsync();
        return (catalog, auth);
    }

    private static CatalogDbContext CatalogAt(string cs) => new(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(cs).Options);

    private static AuthDbContext AuthAt(string cs) => new(new DbContextOptionsBuilder<AuthDbContext>().UseNpgsql(cs).Options);

    private static async Task<(int Code, string[] Lines)> Run(string catalog, string auth)
    {
        var output = new StringWriter();
        var code = await SplitAuth.RunAsync(catalog, auth, output);
        return (code, output.ToString().Trim().ReplaceLineEndings("\n").Split('\n'));
    }

    // The copied column of each table's line.
    private static int[] Copied(string[] lines) =>
        [.. SplitAuth.Tables.Select(t => int.Parse(lines.Single(l => l.StartsWith(t + " ")).Split(' ', StringSplitOptions.RemoveEmptyEntries)[3]))];

    [Fact]
    public async Task It_copies_every_row_with_its_id_and_a_second_run_copies_nothing()
    {
        var (catalog, auth) = await Databases("split_twice");
        Assert.True(await SplitAuth.NotCopiedAsync(catalog, auth));

        var (code, lines) = await Run(catalog, auth);

        Assert.True(code == 0, string.Join("\n", lines));
        Assert.Equal([1, 1, 1, 1, 1, 2, 1], Copied(lines));
        Assert.Equal("0 differences.", lines[^1]);
        Assert.False(await SplitAuth.NotCopiedAsync(catalog, auth));
        await using (var db = AuthAt(auth))
        {
            var tenant = await db.Tenants.SingleAsync();
            Assert.Equal((TenantId, "Acme"), (tenant.Id, tenant.Name));
            Assert.Equal(TenantId, (await db.Users.SingleAsync(x => x.Id == UserId)).TenantId);
            // The sequence moved past the copied ids.
            db.Add(new DataProtectionKey { FriendlyName = "three", Xml = "<key/>" });
            await db.SaveChangesAsync();
            Assert.Equal(3, await db.DataProtectionKeys.MaxAsync(x => x.Id));
            await db.DataProtectionKeys.Where(x => x.Id == 3).ExecuteDeleteAsync();
        }

        (code, lines) = await Run(catalog, auth);

        Assert.True(code == 0, string.Join("\n", lines));
        Assert.Equal([0, 0, 0, 0, 0, 0, 0], Copied(lines));
    }

    [Fact]
    public async Task A_copied_user_signs_in_on_the_auth_database()
    {
        var (catalog, auth) = await Databases("split_login");
        Assert.Equal(0, (await Run(catalog, auth)).Code);
        await using var api = Fx.Hosts.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Auth", auth));

        var client = api.CreateClient();
        Assert.Equal(200, (int)(await LogIn(client, Email)).StatusCode);
        Assert.Equal(TenantId, (Guid)(await Body(await client.GetAsync("/api/auth/me")))["tenantId"]!);
    }

    [Fact]
    public async Task A_row_that_changed_after_the_copy_is_a_difference_and_is_not_overwritten()
    {
        var (catalog, auth) = await Databases("split_differ");
        Assert.Equal(0, (await Run(catalog, auth)).Code);
        await using (var db = AuthAt(auth))
            await db.Tenants.ExecuteUpdateAsync(x => x.SetProperty(t => t.Name, "Renamed"));

        var (code, lines) = await Run(catalog, auth);

        Assert.Equal(1, code);
        Assert.EndsWith("DIFFERENT", lines.Single(l => l.StartsWith("tenants ")));
        Assert.All(lines.Where(l => l.StartsWith("asp_net_users ")), l => Assert.EndsWith("same", l));
        Assert.StartsWith("1 of 7 tables differ.", lines[^1]);
        await using (var db = AuthAt(auth)) Assert.Equal("Renamed", (await db.Tenants.SingleAsync()).Name);
        await using (var db = CatalogAt(catalog)) Assert.Equal("Acme", (await db.Tenants.SingleAsync()).Name);
    }

    [Fact]
    public async Task Migrate_refuses_to_start_while_the_users_are_only_in_the_catalog()
    {
        var (catalog, auth) = await Databases("split_guard");
        await using var api = Fx.Hosts.WithWebHostBuilder(b => b
            .UseSetting("ConnectionStrings:Default", catalog)
            .UseSetting("ConnectionStrings:Auth", auth));
        var output = new StringWriter();

        Assert.Equal(1, await AuthApi.Cli.RunAsync(["migrate"], api.Auth.Services, TextReader.Null, output));
        Assert.EndsWith("The users are still only in the catalog. Copy them first: just net-split-auth", output.ToString().Trim());

        // The test host started data protection, which made a key. `dotnet run -- split-auth` starts no
        // host, and the copy would report this key as a difference.
        await using (var db = AuthAt(auth)) await db.DataProtectionKeys.ExecuteDeleteAsync();
        output.GetStringBuilder().Clear();
        Assert.True(await AuthApi.Cli.RunAsync(["split-auth"], api.Auth.Services, TextReader.Null, output) == 0, output.ToString());
        Assert.True(await AuthApi.Cli.RunAsync(["migrate"], api.Auth.Services, TextReader.Null, output) == 0, output.ToString());
    }
}
