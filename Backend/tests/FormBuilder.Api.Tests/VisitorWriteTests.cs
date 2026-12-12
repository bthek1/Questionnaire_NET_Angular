using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

// Visitors without an account create forms and batteries of any type, then rename and
// fill in what they created. The share token from the create call is their only key.
public class VisitorWriteTests(PostgresFixture fx) : ApiTest(fx)
{
    private static readonly DateTime Time = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private async Task<JsonNode> Create(string url, object body)
    {
        var r = await Anonymous.PostAsJsonAsync(url, body);
        Assert.Equal(201, (int)r.StatusCode);
        return await Body(r);
    }

    private Task<HttpResponseMessage> Rename(string resource, JsonNode row, string? name) =>
        Anonymous.PatchAsJsonAsync($"/api/{resource}/by-token/{(Guid)row["shareToken"]!}", new { name });

    private async Task<BatteryType> SeedBatteryType()
    {
        var a = await Seed(NewType("Slot A"));
        var b = await Seed(NewType("Slot B"));
        return await Seed(new BatteryType { Title = "Intake", FormTypeIds = [b.Id, a.Id] });
    }

    [Fact]
    public async Task A_created_form_can_be_completed_and_belongs_to_the_owner_of_the_type()
    {
        var type = await Seed(NewType("Mood"));

        var form = await Create("/api/forms", new { formTypeId = type.Id, name = " Spring " });
        var submit = await Anonymous.PatchAsJsonAsync(
            $"/api/forms/by-token/{(Guid)form["shareToken"]!}/submit", new { answers = new { q1 = "Ada" } });

        Assert.Equal(200, (int)submit.StatusCode);
        Assert.Equal("Spring", (string?)form["name"]);
        Assert.True((bool)form["isPublicResponse"]!);
        Assert.False((bool)form["canBePublic"]!);
        var own = (await Rows(await Client.GetAsync("/api/forms"))).Single()!;
        Assert.Equal("Ada", (string?)own["answers"]!["q1"]);
        var other = await SignedInClient("other@example.com");
        Assert.Equal("[]", (await Rows(await other.GetAsync("/api/forms"))).ToJsonString());
    }

    [Fact]
    public async Task A_created_battery_has_its_slots_in_order()
    {
        var type = await SeedBatteryType();

        var battery = await Create("/api/batteries", new { batteryTypeId = type.Id, name = "Cohort" });

        Assert.Equal(["Slot B", "Slot A"], battery["forms"]!.AsArray().Select(s => (string?)s!["formTypeName"]));
        Assert.Single((await Rows(await Client.GetAsync("/api/batteries"))));
        await using var db = Db();
        Assert.Equal(2, await db.Forms.CountAsync(x => x.IsPublicResponse));
    }

    // Anyone can create a form and read it by token, so it must not carry earlier answers.
    [Fact]
    public async Task Created_forms_do_not_receive_earlier_answers()
    {
        var type = await SeedBatteryType();
        foreach (var id in type.FormTypeIds)
            await Seed(new Form { FormTypeId = id, AnswersJson = """{"q1": "Patient"}""", SubmittedAt = Time });

        var form = await Create("/api/forms", new { formTypeId = type.FormTypeIds[0] });
        var battery = await Create("/api/batteries", new { batteryTypeId = type.Id });

        foreach (var row in battery["forms"]!.AsArray().Append(form))
        {
            var prior = await Body(await Anonymous.GetAsync($"/api/forms/by-token/{(Guid)row!["shareToken"]!}/prior-answers"));
            Assert.Equal("{}", prior["answers"]!.ToJsonString());
        }
    }

    [Fact]
    public async Task A_visitor_cannot_create_a_public_form()
    {
        var type = await Seed(NewType());

        var r = await Anonymous.PostAsJsonAsync("/api/forms", new { formTypeId = type.Id, isPublic = true });

        Assert.Equal("Only the owner can make a form public.", (string?)(await Errors(r))["isPublic"]![0]);
        await using var db = Db();
        Assert.Equal(0, await db.Forms.CountAsync());
    }

    [Fact]
    public async Task Types_without_an_owner_and_empty_battery_types_cannot_be_used()
    {
        var empty = await Seed(new BatteryType { Title = "Empty" });
        var type = NewType();
        var batteryType = new BatteryType { Title = "Old", FormTypeIds = [type.Id] };
        await using (var db = Db())
        {
            db.AddRange(type, batteryType);
            await db.SaveChangesAsync();
        }
        async Task<string?> Error(string url, object body, string field) =>
            (string?)(await Errors(await Anonymous.PostAsJsonAsync(url, body)))[field]![0];

        Assert.Equal($"Form type \"{type.Id}\" does not exist.", await Error("/api/forms", new { formTypeId = type.Id }, "formTypeId"));
        Assert.Equal($"Battery type \"{batteryType.Id}\" does not exist.", await Error("/api/batteries", new { batteryTypeId = batteryType.Id }, "batteryTypeId"));
        Assert.Equal("This battery type has no forms yet.", await Error("/api/batteries", new { batteryTypeId = empty.Id }, "batteryTypeId"));
        foreach (var url in new[] { "/api/form-types/options", "/api/battery-types/options" })
            Assert.Equal("[]", (await Body(await Anonymous.GetAsync(url))).AsArray().ToJsonString());
    }

    // The owner pages ask for "mine": as a visitor they would show every owner's types.
    [Fact]
    public async Task Own_options_need_a_session_and_include_an_empty_battery_type()
    {
        await SeedBatteryType();
        await Seed(new BatteryType { Title = "Empty" });

        foreach (var url in new[] { "/api/form-types/options", "/api/battery-types/options" })
            Assert.Equal(401, (int)(await Anonymous.GetAsync($"{url}?mine=true")).StatusCode);
        var own = (await Body(await Client.GetAsync("/api/battery-types/options?mine=true"))).AsArray();
        Assert.Equal(["Empty", "Intake"], own.Select(t => (string?)t!["title"]));
    }

    // A dropdown needs the whole list, so the options have no pages.
    [Fact]
    public async Task Options_hold_more_than_one_page_of_types()
    {
        for (var i = 0; i < 101; i++) await Seed(NewType($"Type {i}"));

        Assert.Equal(101, (await Body(await Client.GetAsync("/api/form-types/options?mine=true"))).AsArray().Count);
    }

    [Fact]
    public async Task Options_hold_only_id_and_title_and_an_owner_gets_their_own()
    {
        await SeedBatteryType();
        var other = await SignedInClient("other@example.com");

        foreach (var (url, titles) in new[]
        {
            ("/api/form-types/options", new[] { "Slot A", "Slot B" }),
            ("/api/battery-types/options", ["Intake"]),
        })
        {
            var list = (await Body(await Anonymous.GetAsync(url))).AsArray();
            Assert.Equal(titles, list.Select(t => (string?)t!["title"]));
            Assert.All(list, t => Assert.Equal(["id", "title"], t!.AsObject().Select(p => p.Key)));
            Assert.Equal(titles.Length, (await Body(await Client.GetAsync(url))).AsArray().Count);
            Assert.Equal("[]", (await Body(await other.GetAsync(url))).AsArray().ToJsonString());
        }
    }

    [Fact]
    public async Task A_visitor_renames_what_they_created_until_it_is_submitted()
    {
        var type = await SeedBatteryType();
        var form = await Create("/api/forms", new { formTypeId = type.FormTypeIds[0], name = "Old" });
        var battery = await Create("/api/batteries", new { batteryTypeId = type.Id, name = "Old" });

        foreach (var (resource, row) in new[] { ("forms", form), ("batteries", battery) })
        {
            Assert.Equal("New", (string?)(await Body(await Rename(resource, row, " New ")))["name"]);
            Assert.Equal("New", (string?)(await Body(await Rename(resource, row, null)))["name"]);
            Assert.Equal(400, (int)(await Rename(resource, row, new string('x', 256))).StatusCode);
            Assert.Equal("", (string?)(await Body(await Rename(resource, row, "")))["name"]);
        }

        await using (var db = Db()) await db.Forms.ExecuteUpdateAsync(s => s.SetProperty(x => x.SubmittedAt, Time));
        await AssertProblem(await Rename("forms", form, "Late"), 409, "This form was already submitted.");
        await AssertProblem(await Rename("batteries", battery, "Late"), 409, "This battery is already complete.");
    }

    // A respondent holds the token of an owner's form to answer it, not to rename it.
    [Fact]
    public async Task The_token_of_an_owners_row_cannot_rename_it()
    {
        var type = await SeedBatteryType();
        var form = await Body(await Client.PostAsJsonAsync("/api/forms", new { formTypeId = type.FormTypeIds[0], name = "Mine" }));
        var battery = await Body(await Client.PostAsJsonAsync("/api/batteries", new { batteryTypeId = type.Id, name = "Mine" }));

        await AssertProblem(await Rename("forms", form, "Theirs"), 404, "Form not found.");
        await AssertProblem(await Rename("batteries", battery, "Theirs"), 404, "Battery not found.");
    }

    [Fact]
    public async Task A_visitor_cannot_delete_update_by_id_or_write_types()
    {
        var type = await SeedBatteryType();
        var form = await Create("/api/forms", new { formTypeId = type.FormTypeIds[0] });
        var battery = await Create("/api/batteries", new { batteryTypeId = type.Id });

        HttpResponseMessage[] refused =
        [
            await Anonymous.DeleteAsync($"/api/forms/{(Guid)form["id"]!}"),
            await Anonymous.DeleteAsync($"/api/batteries/{(Guid)battery["id"]!}"),
            await Anonymous.PatchAsJsonAsync($"/api/forms/{(Guid)form["id"]!}", new { answers = new { q1 = "x" } }),
            await Anonymous.PostAsJsonAsync("/api/form-types", new { title = "x" }),
            await Anonymous.PostAsJsonAsync("/api/battery-types", new { title = "x" }),
            await Anonymous.PatchAsJsonAsync($"/api/form-types/{type.FormTypeIds[0]}", new { title = "x" }),
            await Anonymous.DeleteAsync($"/api/battery-types/{type.Id}"),
        ];

        Assert.All(refused, r => Assert.Equal(401, (int)r.StatusCode));
        await using var db = Db();
        Assert.Equal((3, 1, 2), (await db.Forms.CountAsync(), await db.Batteries.CountAsync(), await db.FormTypes.CountAsync()));
    }

    [Fact]
    public async Task Visitor_writes_share_one_limit_and_owners_have_none()
    {
        var type = await SeedBatteryType();
        await using var host = Fx.Factory.WithWebHostBuilder(b => b.UseSetting(AuthSetup.VisitorWritesPerMinute, "2"));
        var visitor = host.CreateClient();
        var body = new { formTypeId = type.FormTypeIds[0] };

        Assert.Equal(201, (int)(await visitor.PostAsJsonAsync("/api/forms", body)).StatusCode);
        Assert.Equal(201, (int)(await visitor.PostAsJsonAsync("/api/batteries", new { batteryTypeId = type.Id })).StatusCode);
        await AssertProblem(await visitor.PostAsJsonAsync("/api/forms", body), 429, "Too many attempts. Try again in a minute.");

        var owner = Fx.OwnerClient(host);
        for (var i = 0; i < 3; i++)
            Assert.Equal(201, (int)(await owner.PostAsJsonAsync("/api/forms", body)).StatusCode);
    }
}
