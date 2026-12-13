using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

// The fixture tenant owns every seeded row. A user of another tenant must not see,
// change, delete or build on any of them: each attempt looks like a missing row.
public class OwnershipTests(PostgresFixture fx) : ApiTest(fx)
{
    private async Task<(FormType Type, Form Form, BatteryType BatteryType, Battery Battery)> SeedOwnerRows()
    {
        var type = await Seed(NewType("Owner type"));
        var form = await Seed(new Form { FormTypeId = type.Id, Name = "Owner form" });
        var batteryType = await Seed(new BatteryType { Title = "Owner battery type", FormTypeIds = [type.Id] });
        var battery = await Seed(new Battery { BatteryTypeId = batteryType.Id, Name = "Owner battery" });
        return (type, form, batteryType, battery);
    }

    [Fact]
    public async Task A_user_of_another_tenant_gets_404_for_every_row_of_the_owner()
    {
        var (type, form, batteryType, battery) = await SeedOwnerRows();
        var other = await SignedInClient("other@example.com");

        (HttpMethod Method, string Url, object? Body)[] calls =
        [
            (HttpMethod.Get, $"/api/form-types/{type.Id}", null),
            (HttpMethod.Patch, $"/api/form-types/{type.Id}", new { title = "Taken" }),
            (HttpMethod.Delete, $"/api/form-types/{type.Id}", null),
            (HttpMethod.Get, $"/api/forms/{form.Id}", null),
            (HttpMethod.Patch, $"/api/forms/{form.Id}", new { name = "Taken" }),
            (HttpMethod.Delete, $"/api/forms/{form.Id}", null),
            (HttpMethod.Get, $"/api/forms/{form.Id}/pdf", null),
            (HttpMethod.Get, $"/api/forms/{form.Id}/events", null),
            (HttpMethod.Get, $"/api/battery-types/{batteryType.Id}", null),
            (HttpMethod.Patch, $"/api/battery-types/{batteryType.Id}", new { title = "Taken" }),
            (HttpMethod.Delete, $"/api/battery-types/{batteryType.Id}", null),
            (HttpMethod.Get, $"/api/batteries/{battery.Id}", null),
            (HttpMethod.Delete, $"/api/batteries/{battery.Id}", null),
        ];
        foreach (var (method, url, body) in calls)
        {
            var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
            var r = await other.SendAsync(request);
            Assert.True(404 == (int)r.StatusCode, $"{method} {url} answered {(int)r.StatusCode}");
        }

        await using var db = Db();
        Assert.Equal("Owner type", (await db.FormTypes.SingleAsync()).Title);
        Assert.Equal("Owner form", (await db.Forms.SingleAsync()).Name);
        Assert.Equal("Owner battery type", (await db.BatteryTypes.SingleAsync()).Title);
        Assert.Equal("Owner battery", (await db.Batteries.SingleAsync()).Name);
    }

    [Theory]
    [InlineData("/api/form-types")]
    [InlineData("/api/forms")]
    [InlineData("/api/battery-types")]
    [InlineData("/api/batteries")]
    public async Task Lists_show_only_the_callers_rows(string url)
    {
        await SeedOwnerRows();
        var other = await SignedInClient("other@example.com");

        Assert.Empty((await Rows(await other.GetAsync(url))));
        Assert.Single((await Rows(await Client.GetAsync(url))));
    }

    [Fact]
    public async Task A_user_of_another_tenant_cannot_deploy_the_owners_form_type()
    {
        var (type, _, _, _) = await SeedOwnerRows();
        var other = await SignedInClient("other@example.com");

        var errors = await Errors(await other.PostAsJsonAsync("/api/forms", new { formTypeId = type.Id }));

        Assert.Equal($"Form type \"{type.Id}\" does not exist.", (string?)errors["formTypeId"]![0]);
    }

    [Fact]
    public async Task A_user_of_another_tenant_cannot_move_their_form_to_the_owners_type()
    {
        var (type, _, _, _) = await SeedOwnerRows();
        var other = await SignedInClient("other@example.com");
        var mine = await Body(await other.PostAsJsonAsync("/api/form-types", new { title = "Mine" }));
        var form = await Body(await other.PostAsJsonAsync("/api/forms", new { formTypeId = (Guid)mine["id"]! }));

        var errors = await Errors(await other.PatchAsJsonAsync($"/api/forms/{form["id"]}", new { formTypeId = type.Id }));

        Assert.Equal($"Form type \"{type.Id}\" does not exist.", (string?)errors["formTypeId"]![0]);
    }

    [Fact]
    public async Task A_user_of_another_tenant_cannot_put_the_owners_form_type_in_a_battery_type()
    {
        var (type, _, _, _) = await SeedOwnerRows();
        var other = await SignedInClient("other@example.com");
        var message = $"Form type \"{type.Id}\" does not exist.";

        var created = await other.PostAsJsonAsync("/api/battery-types", new { title = "Mine", formTypeIds = new[] { type.Id } });
        Assert.Equal(message, (string?)(await Errors(created))["formTypeIds"]![0]);

        var mine = await Body(await other.PostAsJsonAsync("/api/battery-types", new { title = "Mine" }));
        var patched = await other.PatchAsJsonAsync($"/api/battery-types/{mine["id"]}", new { formTypeIds = new[] { type.Id } });
        Assert.Equal(message, (string?)(await Errors(patched))["formTypeIds"]![0]);
    }

    [Fact]
    public async Task A_user_of_another_tenant_cannot_deploy_the_owners_battery_type()
    {
        var (_, _, batteryType, _) = await SeedOwnerRows();
        var other = await SignedInClient("other@example.com");

        var errors = await Errors(await other.PostAsJsonAsync("/api/batteries", new { batteryTypeId = batteryType.Id }));

        Assert.Equal($"Battery type \"{batteryType.Id}\" does not exist.", (string?)errors["batteryTypeId"]![0]);
    }

    // The endpoints refuse such a battery type, so it is written directly.
    [Fact]
    public async Task A_battery_type_with_a_form_type_of_another_tenant_cannot_be_deployed()
    {
        var (type, _, _, _) = await SeedOwnerRows();
        var other = await SignedInClient("other@example.com");
        await using var db = Db();
        var tenant = (await db.Users.SingleAsync(u => u.Email == "other@example.com")).TenantId;
        var mixed = await Seed(new BatteryType { Title = "Mixed", FormTypeIds = [type.Id], TenantId = tenant });

        foreach (var client in new[] { other, Anonymous })
            Assert.Equal(400, (int)(await client.PostAsJsonAsync("/api/batteries", new { batteryTypeId = mixed.Id })).StatusCode);

        Assert.Equal(1, await db.Forms.CountAsync());
    }

    [Fact]
    public async Task Create_sets_the_tenant_from_the_session()
    {
        var other = await SignedInClient("other@example.com");

        await other.PostAsJsonAsync("/api/form-types", new { title = "Mine", tenantId = PostgresFixture.TenantId });
        await other.PostAsJsonAsync("/api/battery-types", new { title = "Mine", tenantId = PostgresFixture.TenantId });

        await using var db = Db();
        var otherId = (await db.Users.SingleAsync(u => u.Email == "other@example.com")).TenantId;
        Assert.Equal(otherId, (await db.FormTypes.SingleAsync()).TenantId);
        Assert.Equal(otherId, (await db.BatteryTypes.SingleAsync()).TenantId);
    }

    // Rows from before accounts existed. Seed would give them the fixture owner.
    private async Task AddOwnerless()
    {
        await using var db = Db();
        db.Add(NewType("Old type"));
        db.Add(new BatteryType { Title = "Old battery type" });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Rows_without_an_owner_are_hidden_from_everyone()
    {
        await AddOwnerless();

        Assert.Empty((await Rows(await Client.GetAsync("/api/form-types"))));
        Assert.Empty((await Rows(await Client.GetAsync("/api/battery-types"))));
    }

    [Fact]
    public async Task Create_user_claims_the_rows_without_an_owner()
    {
        await AddOwnerless();
        await Seed(NewType("Owner type"));
        var output = new StringWriter();

        await UserCli.CreateUserAsync(Fx.Factory.Services, "admin@example.com", null, new StringReader(Password), output);

        Assert.Equal(
            "Created admin@example.com.\nClaimed 1 form types and 1 battery types that had no owner.",
            output.ToString().Trim().ReplaceLineEndings("\n"));
        var admin = await SignedInClient("admin@example.com", register: false);
        Assert.Equal("Old type", (string?)(await Rows(await admin.GetAsync("/api/form-types"))).Single()!["title"]);
        Assert.Single((await Rows(await admin.GetAsync("/api/battery-types"))));
        Assert.Equal("Owner type", (string?)(await Rows(await Client.GetAsync("/api/form-types"))).Single()!["title"]);
    }

    [Fact]
    public async Task Cli_runs_migrate_and_create_user_and_starts_the_server_otherwise()
    {
        await AddOwnerless();
        var output = new StringWriter();

        Assert.Equal(0, await Cli.RunAsync(["migrate"], Fx.Factory.Services, new StringReader(""), output));
        Assert.StartsWith("1 form types and 1 battery types have no owner", output.ToString());

        Assert.Equal(0, await Cli.RunAsync(["create-user", "admin@example.com"], Fx.Factory.Services, new StringReader(Password), output));
        Assert.Equal(1, await Cli.RunAsync(["create-user", "not-an-email"], Fx.Factory.Services, new StringReader(Password), output));
        Assert.Null(await Cli.RunAsync([], Fx.Factory.Services, new StringReader(""), output));
    }

    [Fact]
    public async Task Migrate_reports_rows_without_an_owner()
    {
        await using var db = Db();
        Assert.Null(await Database.OwnerlessReportAsync(db));

        await AddOwnerless();

        Assert.Equal(
            "1 form types and 1 battery types have no owner, so nobody can see them. " +
            "Run `just net-create-user <email>` to create a user who owns them.",
            await Database.OwnerlessReportAsync(db));
    }
}
