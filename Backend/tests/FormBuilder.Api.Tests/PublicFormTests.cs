using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

// Public forms: the owner lists a form, and visitors without an account browse,
// preview and complete it.
public class PublicFormTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string NotListable = "A battery form or a public response cannot be listed publicly.";

    private async Task<Form> SeedForm(bool isPublic = true, string title = "Test Form", string name = "")
    {
        var type = await Seed(NewType(title));
        return await Seed(new Form { FormTypeId = type.Id, Name = name, IsPublic = isPublic });
    }

    [Fact]
    public async Task A_form_is_private_unless_the_owner_says_otherwise()
    {
        var type = await Seed(NewType());

        var byDefault = await Body(await Client.PostAsJsonAsync("/api/forms", new { formTypeId = type.Id }));
        var listed = await Body(await Client.PostAsJsonAsync("/api/forms", new { formTypeId = type.Id, isPublic = true }));

        Assert.False((bool)byDefault["isPublic"]!);
        Assert.False((bool)byDefault["isPublicResponse"]!);
        Assert.True((bool)byDefault["canBePublic"]!);
        Assert.True((bool)listed["isPublic"]!);
    }

    [Fact]
    public async Task Patch_switches_public_and_leaves_it_alone_when_not_sent()
    {
        var form = await SeedForm(isPublic: false);
        var url = $"/api/forms/{form.Id}";

        Assert.True((bool)(await Body(await Patch(url, new { isPublic = true })))["isPublic"]!);
        Assert.True((bool)(await Body(await Patch(url, new { name = "Renamed" })))["isPublic"]!);
        Assert.False((bool)(await Body(await Patch(url, new { isPublic = false })))["isPublic"]!);
    }

    [Fact]
    public async Task Battery_slots_and_public_responses_cannot_be_public()
    {
        var type = await Seed(NewType());
        var batteryType = await Seed(new BatteryType { Title = "Battery", FormTypeIds = [type.Id] });
        var battery = await Seed(new Battery { BatteryTypeId = batteryType.Id });
        var slot = await Seed(new Form { FormTypeId = type.Id, BatteryId = battery.Id, BatteryOrder = 0 });
        var response = await Seed(new Form { FormTypeId = type.Id, IsPublicResponse = true });

        foreach (var form in new[] { slot, response })
        {
            var url = $"/api/forms/{form.Id}";
            Assert.False((bool)(await Body(await Client.GetAsync(url)))["canBePublic"]!);
            Assert.Equal(NotListable, (string?)(await Errors(await Patch(url, new { isPublic = true })))["isPublic"]![0]);
            // Other edits, and isPublic: false, still work.
            Assert.Equal(200, (int)(await Patch(url, new { name = "Renamed", isPublic = false })).StatusCode);
        }
        await using var db = Db();
        Assert.False(await db.Forms.AnyAsync(x => x.IsPublic));
    }

    [Fact]
    public async Task Another_user_cannot_make_the_owners_form_public()
    {
        var form = await SeedForm(isPublic: false);
        var other = await SignedInClient("other@example.com");

        await AssertProblem(await other.PatchAsJsonAsync($"/api/forms/{form.Id}", new { isPublic = true }), 404, "Form not found.");

        await using var db = Db();
        Assert.False((await db.Forms.SingleAsync()).IsPublic);
    }

    [Fact]
    public async Task Visitors_see_the_public_forms_of_every_owner_newest_first()
    {
        var first = await SeedForm(title: "First", name: "Spring");
        await SeedForm(isPublic: false, title: "Private");
        var other = await SignedInClient("other@example.com");
        var type = await Body(await other.PostAsJsonAsync("/api/form-types", new { title = "Second" }));
        await other.PostAsJsonAsync("/api/forms", new { formTypeId = (Guid)type["id"]!, isPublic = true });

        var list = (await Body(await Anonymous.GetAsync("/api/public/forms"))).AsArray();

        Assert.Equal(["Second", "First"], list.Select(f => (string?)f!["title"]));
        Assert.Equal(first.Id, (Guid)list[1]!["id"]!);
        Assert.Equal("Spring", (string?)list[1]!["name"]);
    }

    // The share token reads and writes the answers, so it must never leave through here.
    [Fact]
    public async Task Public_responses_hold_no_token_answers_or_owner()
    {
        var type = await Seed(NewType());
        var form = await Seed(new Form
        {
            FormTypeId = type.Id, IsPublic = true, AnswersJson = """{"q1": "secret answer"}""", MetricsJson = """{"m": 42}""",
        });

        var list = await Anonymous.GetAsync("/api/public/forms");
        var one = await Anonymous.GetAsync($"/api/public/forms/{form.Id}");

        Assert.Equal(["id", "title", "name", "createdAt"], (await Body(list))[0]!.AsObject().Select(p => p.Key));
        Assert.Equal(["id", "title", "name", "createdAt", "formJson"], (await Body(one)).AsObject().Select(p => p.Key));
        foreach (var r in new[] { list, one })
        {
            var text = await r.Content.ReadAsStringAsync();
            Assert.DoesNotContain(form.ShareToken.ToString(), text);
            Assert.DoesNotContain("secret answer", text);
            Assert.DoesNotContain(PostgresFixture.OwnerId.ToString(), text);
        }
        Assert.True(JsonEquals((await Body(one))["formJson"], type.FormJson));
    }

    [Fact]
    public async Task A_private_form_looks_like_a_missing_one()
    {
        var form = await SeedForm(isPublic: false);

        await AssertProblem(await Anonymous.GetAsync($"/api/public/forms/{form.Id}"), 404, "Form not found.");
        await AssertProblem(await Anonymous.GetAsync($"/api/public/forms/{Guid.NewGuid()}"), 404, "Form not found.");
    }

    private static string Responses(Guid id) => $"/api/public/forms/{id}/responses";

    private async Task<Guid> Start(Guid id)
    {
        var r = await Anonymous.PostAsync(Responses(id), null);
        Assert.Equal(201, (int)r.StatusCode);
        var body = (await Body(r)).AsObject();
        Assert.Equal(["shareToken"], body.Select(p => p.Key));
        return (Guid)body["shareToken"]!;
    }

    private Task<HttpResponseMessage> Submit(Guid token, string answer) =>
        Anonymous.PatchAsJsonAsync($"/api/forms/by-token/{token}/submit", new { answers = new { q1 = answer } });

    [Fact]
    public async Task Each_visitor_completes_a_separate_copy()
    {
        var form = await SeedForm(name: "Spring");

        var ada = await Start(form.Id);
        var bob = await Start(form.Id);
        Assert.Equal(200, (int)(await Submit(ada, "Ada")).StatusCode);
        Assert.Equal(200, (int)(await Submit(bob, "Bob")).StatusCode);

        Assert.Equal(3, new HashSet<Guid> { ada, bob, form.ShareToken }.Count);
        await using var db = Db();
        var listed = await db.Forms.SingleAsync(x => x.Id == form.Id);
        Assert.True(listed.IsPublic);
        Assert.Null(listed.SubmittedAt);
        Assert.Equal("{}", listed.AnswersJson);
        var copies = await db.Forms.Where(x => x.IsPublicResponse).ToListAsync();
        Assert.Equal(2, copies.Count);
        Assert.All(copies, c => Assert.Equal((form.FormTypeId, "Spring", false), (c.FormTypeId, c.Name, c.IsPublic)));
        // The owner reads both; the public list still holds only the original.
        Assert.Equal(3, (await Body(await Client.GetAsync("/api/forms"))).AsArray().Count);
        Assert.Single((await Body(await Anonymous.GetAsync("/api/public/forms"))).AsArray());
    }

    [Fact]
    public async Task A_private_form_cannot_be_started()
    {
        var form = await SeedForm(isPublic: false);

        await AssertProblem(await Anonymous.PostAsync(Responses(form.Id), null), 404, "Form not found.");

        await using var db = Db();
        Assert.Equal(1, await db.Forms.CountAsync());
    }

    [Fact]
    public async Task Making_a_form_private_stops_new_starts_but_not_a_started_response()
    {
        var form = await SeedForm();
        var token = await Start(form.Id);

        await Patch($"/api/forms/{form.Id}", new { isPublic = false });

        Assert.Equal(404, (int)(await Anonymous.PostAsync(Responses(form.Id), null)).StatusCode);
        Assert.Equal(200, (int)(await Submit(token, "Ada")).StatusCode);
    }

    [Fact]
    public async Task Public_responses_neither_receive_nor_supply_prior_answers()
    {
        var form = await SeedForm();
        var visitor = await Start(form.Id);
        var privateForm = await Seed(new Form { FormTypeId = form.FormTypeId });
        async Task<string> Prior(Guid token) =>
            (await Body(await Anonymous.GetAsync($"/api/forms/by-token/{token}/prior-answers")))["answers"]!.ToJsonString();

        await Submit(visitor, "Stranger");
        Assert.Equal("{}", await Prior(privateForm.ShareToken));

        await Submit(privateForm.ShareToken, "Patient");
        Assert.Equal("{}", await Prior(await Start(form.Id)));
        // A private repeat still gets the private answers.
        var repeat = await Seed(new Form { FormTypeId = form.FormTypeId });
        Assert.Equal("""{"q1":"Patient"}""", await Prior(repeat.ShareToken));
    }

    [Fact]
    public async Task Starts_from_one_address_are_limited_without_blocking_login()
    {
        var form = await SeedForm();
        await using var host = Fx.Factory.WithWebHostBuilder(b => b.UseSetting(AuthSetup.PublicStartsPerMinute, "2"));
        var client = host.CreateClient();
        await client.PostAsync(Responses(form.Id), null);
        await client.PostAsync(Responses(form.Id), null);

        await AssertProblem(await client.PostAsync(Responses(form.Id), null), 429, "Too many attempts. Try again in a minute.");

        await using var db = Db();
        Assert.Equal(2, await db.Forms.CountAsync(x => x.IsPublicResponse));
        Assert.Equal(200, (int)(await client.GetAsync($"/api/public/forms/{form.Id}")).StatusCode);
        Assert.Equal(200, (int)(await LogIn(client, PostgresFixture.OwnerEmail)).StatusCode);
    }

    [Fact]
    public async Task What_a_visitor_does_reaches_only_the_owner()
    {
        var form = await SeedForm(name: "Spring");
        var token = await Start(form.Id);
        var events = new[] { new { seq = 0, type = "started", at = "2026-01-01T00:00:00Z", payload = new { } } };
        Assert.Equal(204, (int)(await Anonymous.PostAsJsonAsync($"/api/forms/by-token/{token}/events", new { events })).StatusCode);

        // The copy is in progress; the listed form stays untouched.
        var activity = (await Body(await Client.GetAsync("/api/forms/activity"))).AsArray().Single()!;
        var copy = (Guid)activity["formId"]!;
        Assert.NotEqual(form.Id, copy);
        Assert.Equal("Spring", (string?)activity["name"]);
        Assert.Single((await Body(await Client.GetAsync($"/api/forms/{copy}/events"))).AsArray());
        await using var db = Db();
        Assert.Null((await db.Forms.SingleAsync(x => x.Id == form.Id)).StartedAt);

        var other = await SignedInClient("other@example.com");
        foreach (var url in new[] { $"/api/forms/{copy}", $"/api/forms/{copy}/events", $"/api/forms/{copy}/pdf" })
        {
            Assert.Equal(404, (int)(await other.GetAsync(url)).StatusCode);
            Assert.Equal(401, (int)(await Anonymous.GetAsync(url)).StatusCode);
        }
        Assert.Equal(404, (int)(await Anonymous.GetAsync($"/api/public/forms/{copy}")).StatusCode);
    }

    [Fact]
    public async Task Deleting_the_listed_form_keeps_the_responses()
    {
        var form = await SeedForm();
        var token = await Start(form.Id);

        Assert.Equal(204, (int)(await Client.DeleteAsync($"/api/forms/{form.Id}")).StatusCode);

        Assert.Equal(200, (int)(await Submit(token, "Ada")).StatusCode);
        await using var db = Db();
        Assert.True((await db.Forms.SingleAsync()).IsPublicResponse);
        Assert.Equal("[]", (await Body(await Anonymous.GetAsync("/api/public/forms"))).ToJsonString());
    }

    [Fact]
    public async Task The_preview_follows_edits_to_the_form_type()
    {
        var form = await SeedForm();

        await Patch($"/api/form-types/{form.FormTypeId}", new { title = "New title", formJson = new { pages = new[] { new { name = "v2" } } } });

        var body = await Body(await Anonymous.GetAsync($"/api/public/forms/{form.Id}"));
        Assert.Equal("New title", (string?)body["title"]);
        Assert.True(JsonEquals(body["formJson"], """{"pages": [{"name": "v2"}]}"""));
    }
}
