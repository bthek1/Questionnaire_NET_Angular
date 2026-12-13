using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

// Forms of public types are open: visitors without an account find its share token in the list and fill in
// the one form together, until it is submitted. The submitted answers are only for the owner.
public class SharedFormTests(PostgresFixture fx) : ApiTest(fx)
{
    private static readonly DateTime Time = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private async Task<JsonNode> Listed(Guid id) =>
        (await Rows(await Anonymous.GetAsync($"{Public}/forms"))).Single(f => (Guid)f!["id"]! == id)!;

    private static string ByToken(Guid token) => $"{Public}/forms/by-token/{token}";

    private static Task<HttpResponseMessage> Submit(HttpClient client, Guid token, string answer) =>
        client.PatchAsJsonAsync($"{ByToken(token)}/submit", new { answers = new { q1 = answer } });

    [Fact]
    public async Task A_visitor_opens_and_submits_any_form_from_the_list()
    {
        var type = await Seed(NewType());
        var id = (Guid)(await Body(await Client.PostAsJsonAsync("/api/forms", new { formTypeId = type.Id, name = "Spring" })))["id"]!;

        var token = (Guid)(await Listed(id))["shareToken"]!;
        var open = await Body(await Anonymous.GetAsync(ByToken(token)));
        Assert.True(JsonEquals(open["formType"]!["formJson"], type.FormJson));
        Assert.Equal(200, (int)(await Submit(Anonymous, token, "Ada")).StatusCode);

        // The same form, not a copy.
        var own = (await Rows(await Client.GetAsync("/api/forms"))).Single()!;
        Assert.Equal((id, "Ada"), ((Guid)own["id"]!, (string?)own["answers"]!["q1"]));
    }

    [Fact]
    public async Task The_token_leaves_the_list_once_the_form_is_submitted()
    {
        var type = await Seed(NewType());
        var pending = await Seed(new Form { FormTypeId = type.Id });
        var started = await Seed(new Form { FormTypeId = type.Id, StartedAt = Time });
        var submitted = await Seed(new Form { FormTypeId = type.Id, StartedAt = Time, SubmittedAt = Time });

        Assert.Equal(pending.ShareToken, (Guid)(await Listed(pending.Id))["shareToken"]!);
        Assert.Equal(started.ShareToken, (Guid)(await Listed(started.Id))["shareToken"]!);
        Assert.Equal(Guid.Empty, (Guid)(await Listed(submitted.Id))["shareToken"]!);
    }

    // Everyone could read the token while the form was open, so it must stop working.
    [Fact]
    public async Task A_known_token_shows_the_submitted_answers_only_to_the_owner()
    {
        var type = await Seed(NewType());
        var form = await Seed(new Form
        {
            FormTypeId = type.Id, SubmittedAt = Time, FormJsonSnapshot = """{"title": "secret answer"}""",
            AnswersJson = """{"q1": "secret answer"}""", MetricsJson = """{"m": "secret answer"}""",
        });

        foreach (var client in new[] { Anonymous, await SignedInClient("other@example.com") })
        {
            var r = await client.GetAsync(ByToken(form.ShareToken));
            var text = await r.Content.ReadAsStringAsync();
            var body = await Body(r);
            Assert.DoesNotContain("secret answer", text);
            Assert.DoesNotContain(PostgresFixture.OwnerId.ToString(), text);
            Assert.DoesNotContain(PostgresFixture.TenantId.ToString(), text);
            // The take page says "Already submitted" from these.
            Assert.NotNull(body["submittedAt"]);
            Assert.Equal(type.Title, (string?)body["formType"]!["title"]);
        }
        var own = await Body(await Client.GetAsync(ByToken(form.ShareToken)));
        Assert.Equal("secret answer", (string?)own["answers"]!["q1"]);
    }

    [Fact]
    public async Task Only_the_owner_opens_a_form_by_id()
    {
        var type = await Seed(NewType());
        var form = await Seed(new Form { FormTypeId = type.Id });
        var other = await SignedInClient("other@example.com");

        foreach (var url in new[] { $"/api/forms/{form.Id}", $"/api/forms/{form.Id}/events", $"/api/forms/{form.Id}/pdf" })
        {
            // 401, so an owner whose session ended is sent to login.
            Assert.Equal(401, (int)(await Anonymous.GetAsync(url)).StatusCode);
            await AssertProblem(await other.GetAsync(url), 404, "Form not found.");
        }
        Assert.Equal(form.ShareToken, (Guid)(await Body(await Client.GetAsync($"/api/forms/{form.Id}")))["shareToken"]!);
    }

    // Anyone has the token of an open form, so a token must not lead to another person's answers.
    [Fact]
    public async Task Only_the_owner_receives_prior_answers_and_visitors_never_supply_them()
    {
        var type = await Seed(NewType());
        await Seed(new Form { FormTypeId = type.Id, AnswersJson = """{"q1": "Patient"}""", SubmittedAt = Time });
        await Seed(new Form
        {
            FormTypeId = type.Id, AnswersJson = """{"q1": "Stranger"}""", SubmittedAt = Time.AddDays(1), CreatedByVisitor = true,
        });
        var open = await Seed(new Form { FormTypeId = type.Id });
        async Task<string> Prior(HttpClient client) =>
            (await Body(await client.GetAsync($"{ByToken(open.ShareToken)}/prior-answers")))["answers"]!.ToJsonString();

        Assert.Equal("{}", await Prior(Anonymous));
        Assert.Equal("{}", await Prior(await SignedInClient("other@example.com")));
        Assert.Equal("""{"q1":"Patient"}""", await Prior(Client));
    }
}
