using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

// A form type is public or private. The forms of a private type are only for the users of
// its tenant; those of a public type are for everyone, with or without an account.
public class PrivateFormTypeTests(PostgresFixture fx) : ApiTest(fx)
{
    private static FormType Private(string title = "Private")
    {
        var type = NewType(title);
        type.IsPublic = false;
        return type;
    }

    // Everyone who is not in the tenant of the fixture.
    private async Task<(string Who, HttpClient Client)[]> Outsiders() =>
        [("a visitor", Anonymous), ("another tenant", await SignedInClient("other@example.com"))];

    private static object Started => new
    {
        events = new[] { new { seq = 0, type = "started", at = "2026-01-02T03:04:05Z", payload = new { answers = new { } } } },
    };

    [Fact]
    public async Task A_type_is_public_unless_it_is_created_private_and_can_be_switched()
    {
        var open = await Body(await Client.PostAsJsonAsync("/api/form-types", new { title = "Open" }));
        var closed = await Body(await Client.PostAsJsonAsync("/api/form-types", new { title = "Closed", isPublic = false }));
        Assert.True((bool)open["isPublic"]!);
        Assert.False((bool)closed["isPublic"]!);

        var renamed = await Body(await Patch($"/api/form-types/{closed["id"]}", new { title = "Renamed" }));
        Assert.False((bool)renamed["isPublic"]!);
        var switched = await Body(await Patch($"/api/form-types/{closed["id"]}", new { isPublic = true }));
        Assert.Equal((true, "Renamed"), ((bool)switched["isPublic"]!, (string?)switched["title"]));
    }

    [Fact]
    public async Task Every_share_token_endpoint_of_a_private_form_answers_404_to_outsiders()
    {
        var type = await Seed(Private());
        // CreatedByVisitor, so that the rename is refused for being private, not for its creator.
        var form = await Seed(new Form { FormTypeId = type.Id, Name = "Own", CreatedByVisitor = true });
        var batteryType = await Seed(new BatteryType { Title = "Intake", FormTypeIds = [type.Id] });
        var battery = await Seed(new Battery { BatteryTypeId = batteryType.Id, Name = "Own" });
        await Seed(new Form { FormTypeId = type.Id, BatteryId = battery.Id, BatteryOrder = 0, CreatedByVisitor = true });
        var f = $"{Public}/forms/by-token/{form.ShareToken}";
        var b = $"{Public}/batteries/by-token/{battery.ShareToken}";

        foreach (var (who, client) in await Outsiders())
        {
            HttpResponseMessage[] refused =
            [
                await client.GetAsync(f),
                await client.GetAsync($"{f}/prior-answers"),
                await client.GetAsync($"{f}/events"),
                await client.GetAsync($"{f}/events/stream", HttpCompletionOption.ResponseHeadersRead),
                await client.PostAsJsonAsync($"{f}/events", Started),
                await client.PatchAsJsonAsync(f, new { name = "Taken" }),
                await client.PatchAsJsonAsync($"{f}/submit", new { answers = new { q1 = "x" } }),
                await client.GetAsync(b),
                await client.PatchAsJsonAsync(b, new { name = "Taken" }),
            ];
            Assert.All(refused, r => Assert.True(404 == (int)r.StatusCode,
                $"{who}: {r.RequestMessage!.Method} {r.RequestMessage.RequestUri} answered {(int)r.StatusCode}"));
        }

        await using var db = Db();
        Assert.Equal(0, await db.RespondentEvents.CountAsync());
        Assert.False(await db.Forms.AnyAsync(x => x.SubmittedAt != null || x.Name == "Taken"));
        Assert.Equal("Own", (await db.Batteries.SingleAsync()).Name);
    }

    [Fact]
    public async Task Every_user_of_the_tenant_fills_in_a_private_form()
    {
        var type = await Seed(Private());
        var form = await Seed(new Form { FormTypeId = type.Id });
        var colleague = await ColleagueClient();
        var url = $"{Public}/forms/by-token/{form.ShareToken}";

        Assert.Equal(200, (int)(await colleague.GetAsync(url)).StatusCode);
        Assert.Equal(200, (int)(await colleague.GetAsync($"{url}/prior-answers")).StatusCode);
        Assert.Equal(204, (int)(await colleague.PostAsJsonAsync($"{url}/events", Started)).StatusCode);
        Assert.Single((await Body(await Client.GetAsync($"{url}/events"))).AsArray());
        Assert.Equal(200, (int)(await colleague.PatchAsJsonAsync($"{url}/submit", new { answers = new { q1 = "Ada" } })).StatusCode);

        var seen = await Body(await Client.GetAsync($"/api/forms/{form.Id}"));
        Assert.Equal("Ada", (string?)seen["answers"]!["q1"]);
    }

    [Fact]
    public async Task Outsiders_cannot_create_from_a_private_type_or_see_it_in_the_options()
    {
        var closed = await Seed(Private());
        var open = await Seed(NewType("Open"));
        // One private form type makes the whole battery type private.
        var mixed = await Seed(new BatteryType { Title = "Mixed", FormTypeIds = [open.Id, closed.Id] });
        await Seed(new BatteryType { Title = "Open battery", FormTypeIds = [open.Id] });

        foreach (var (who, client) in await Outsiders())
        {
            var form = await Errors(await client.PostAsJsonAsync($"{Public}/forms", new { formTypeId = closed.Id }));
            Assert.Equal($"Form type \"{closed.Id}\" does not exist.", (string?)form["formTypeId"]![0]);
            var battery = await Errors(await client.PostAsJsonAsync($"{Public}/batteries", new { batteryTypeId = mixed.Id }));
            Assert.Equal($"Battery type \"{mixed.Id}\" does not exist.", (string?)battery["batteryTypeId"]![0]);
            Assert.True(await Options(client, $"{Public}/form-types") is ["Open True"], who);
            Assert.True(await Options(client, $"{Public}/battery-types") is ["Open battery True"], who);
        }

        Assert.Equal(["Open True", "Private False"], await Options(Client, "/api/form-types"));
        Assert.Equal(["Mixed False", "Open battery True"], await Options(Client, "/api/battery-types"));
        Assert.Equal(201, (int)(await Client.PostAsJsonAsync("/api/forms", new { formTypeId = closed.Id })).StatusCode);
        Assert.Equal(201, (int)(await Client.PostAsJsonAsync("/api/batteries", new { batteryTypeId = mixed.Id })).StatusCode);
    }

    private static async Task<string[]> Options(HttpClient client, string url) =>
        [.. (await Body(await client.GetAsync($"{url}/options"))).AsArray().Select(t => $"{t!["title"]} {(bool)t["isPublic"]!}")];

    [Fact]
    public async Task The_public_page_leaves_out_private_forms_and_the_batteries_that_hold_one()
    {
        var closed = await Seed(Private());
        var open = await Seed(NewType("Open"));
        foreach (var type in new[] { closed, open }) await Seed(new Form { FormTypeId = type.Id, Name = $"{type.Title} form" });
        var batteryType = await Seed(new BatteryType { Title = "Mixed", FormTypeIds = [open.Id, closed.Id] });
        var mixed = await Seed(new Battery { BatteryTypeId = batteryType.Id, Name = "Mixed" });
        await Seed(new Form { FormTypeId = closed.Id, BatteryId = mixed.Id, BatteryOrder = 0 });
        var plain = await Seed(new Battery { BatteryTypeId = batteryType.Id, Name = "Plain" });
        await Seed(new Form { FormTypeId = open.Id, BatteryId = plain.Id, BatteryOrder = 0 });

        var forms = await Body(await Anonymous.GetAsync($"{Public}/forms?search=form"));
        Assert.Equal((1, "Open form"), ((int)forms["total"]!, (string?)forms["items"]![0]!["name"]));
        Assert.Equal(["Open"], (await Body(await Anonymous.GetAsync($"{Public}/forms/counts"))).AsArray().Select(c => (string?)c!["title"]));
        Assert.Equal(["Plain"], (await Rows(await Anonymous.GetAsync($"{Public}/batteries"))).Select(b => (string?)b!["name"]));

        Assert.Equal(4, (await Rows(await Client.GetAsync("/api/forms"))).Count);
        Assert.Equal(2, (await Body(await Client.GetAsync("/api/forms/counts"))).AsArray().Count);
        var own = await Rows(await Client.GetAsync("/api/batteries?sort=name"));
        Assert.Equal([("Mixed", false), ("Plain", true)], own.Select(b => ((string)b!["name"]!, (bool)b["isPublic"]!)));
    }

    [Fact]
    public async Task Switching_a_type_applies_to_its_existing_forms_at_once()
    {
        var type = await Seed(NewType());
        var form = await Seed(new Form { FormTypeId = type.Id });
        var url = $"{Public}/forms/by-token/{form.ShareToken}";
        Assert.Equal(200, (int)(await Anonymous.GetAsync(url)).StatusCode);

        await Patch($"/api/form-types/{type.Id}", new { isPublic = false });
        await AssertProblem(await Anonymous.GetAsync(url), 404, "Form not found.");
        await AssertProblem(await Anonymous.PatchAsJsonAsync($"{url}/submit", new { }), 404, "Form not found.");

        await Patch($"/api/form-types/{type.Id}", new { isPublic = true });
        Assert.Equal(200, (int)(await Anonymous.PatchAsJsonAsync($"{url}/submit", new { })).StatusCode);
    }

    // Someone has the form open while the owner makes the type private.
    [Fact]
    public async Task Nothing_more_is_stored_after_the_switch_and_the_answers_so_far_stay_with_the_owner()
    {
        var type = await Seed(NewType());
        var form = await Seed(new Form { FormTypeId = type.Id });
        var url = $"{Public}/forms/by-token/{form.ShareToken}/events";
        Assert.Equal(204, (int)(await Anonymous.PostAsJsonAsync(url, Started)).StatusCode);

        await Patch($"/api/form-types/{type.Id}", new { isPublic = false });
        var late = new { events = new[] { new { seq = 1, type = "value_changed", at = "2026-01-02T03:04:06Z", payload = new { name = "q1", value = "late" } } } };

        await AssertProblem(await Anonymous.PostAsJsonAsync(url, late), 404, "Form not found.");
        await AssertProblem(await Anonymous.GetAsync(url), 404, "Form not found.");
        Assert.Single((await Body(await Client.GetAsync($"/api/forms/{form.Id}/events"))).AsArray());
    }

    [Fact]
    public async Task A_submitted_form_of_a_private_type_is_hidden_too()
    {
        var type = await Seed(Private());
        var form = await Seed(new Form { FormTypeId = type.Id, AnswersJson = """{"q1": "Ada"}""", SubmittedAt = DateTime.UtcNow });

        foreach (var (_, client) in await Outsiders())
        foreach (var path in new[] { "", "/events", "/events/stream" })
            await AssertProblem(await client.GetAsync($"{Public}/forms/by-token/{form.ShareToken}{path}"), 404, "Form not found.");

        Assert.Equal("Ada", (string?)(await Body(await Client.GetAsync($"{Public}/forms/by-token/{form.ShareToken}")))["answers"]!["q1"]);
    }

    [Fact]
    public async Task Moving_a_form_to_a_private_type_makes_it_private()
    {
        var open = await Seed(NewType("Open"));
        var closed = await Seed(Private());
        var form = await Seed(new Form { FormTypeId = open.Id });
        var url = $"{Public}/forms/by-token/{form.ShareToken}";
        Assert.Equal(200, (int)(await Anonymous.GetAsync(url)).StatusCode);

        Assert.Equal(200, (int)(await Patch($"/api/forms/{form.Id}", new { formTypeId = closed.Id })).StatusCode);

        Assert.Equal(404, (int)(await Anonymous.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task A_null_access_changes_nothing_and_another_type_is_refused()
    {
        var type = await Seed(Private());
        var url = $"/api/form-types/{type.Id}";

        Assert.False((bool)(await Body(await Patch(url, new { isPublic = (bool?)null })))["isPublic"]!);
        await AssertUnreadableBody(await Patch(url, new { isPublic = "yes" }));
        await AssertUnreadableBody(await PostJson("/api/form-types", """{"title": "T", "isPublic": "yes"}"""));
        Assert.False((bool)(await Body(await Client.GetAsync(url)))["isPublic"]!);
    }

    [Fact]
    public async Task A_user_of_another_tenant_creates_renames_and_completes_public_forms()
    {
        var type = await Seed(NewType("Open"));
        await Seed(new Form { FormTypeId = type.Id, AnswersJson = """{"q1": "Patient"}""", SubmittedAt = DateTime.UtcNow });
        var batteryType = await Seed(new BatteryType { Title = "Open battery", FormTypeIds = [type.Id] });
        var other = await SignedInClient("other@example.com");

        var form = await Body(await other.PostAsJsonAsync($"{Public}/forms", new { formTypeId = type.Id, name = "Old" }));
        var battery = await Body(await other.PostAsJsonAsync($"{Public}/batteries", new { batteryTypeId = batteryType.Id, name = "Old" }));
        var url = $"{Public}/forms/by-token/{form["shareToken"]}";

        Assert.Equal("{}", (await Body(await other.GetAsync($"{url}/prior-answers")))["answers"]!.ToJsonString());
        Assert.Equal(200, (int)(await other.PatchAsJsonAsync(url, new { name = "New" })).StatusCode);
        Assert.Equal(200, (int)(await other.PatchAsJsonAsync($"{Public}/batteries/by-token/{battery["shareToken"]}", new { name = "New" })).StatusCode);
        Assert.Equal(200, (int)(await other.PatchAsJsonAsync($"{url}/submit", new { answers = new { q1 = "Ada" } })).StatusCode);

        // The tenant of the type owns the result, and the creator no longer reads the answers.
        Assert.Equal("{}", (await Body(await other.GetAsync(url)))["answers"]!.ToJsonString());
        Assert.Equal(404, (int)(await other.GetAsync($"/api/forms/{form["id"]}")).StatusCode);
        Assert.Equal("Ada", (string?)(await Body(await Client.GetAsync($"/api/forms/{form["id"]}")))["answers"]!["q1"]);
        await using var db = Db();
        Assert.Equal(2, await db.Forms.CountAsync(x => x.CreatedByVisitor));
    }

    [Fact]
    public async Task The_migration_keeps_existing_types_public()
    {
        var conn = await Fx.CreateDatabaseAsync("public_types");
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(conn).Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("AddTenants");
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO form_types (id, title, form_json, created_at, updated_at) VALUES ({Guid.NewGuid()}, 'Old', '{{}}', now(), now())");

        await migrator.MigrateAsync();

        Assert.True((await db.FormTypes.SingleAsync()).IsPublic);
    }
}
