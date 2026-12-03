using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using QuestionnaireBuilder.Api.Data;

namespace QuestionnaireBuilder.Api.Tests;

// Edge cases of the DRF-compatible contract that the per-resource test files do not pin down.
public class ContractTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string Unknown = "6b0f5e8e-3c1a-4a52-9d55-1c2f1e7b9a10";

    private Task<HttpResponseMessage> PostJson(string url, string json) =>
        Client.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json"));

    private Task<HttpResponseMessage> PatchJson(string url, string json) =>
        Client.PatchAsync(url, new StringContent(json, Encoding.UTF8, "application/json"));

    private static async Task<string> OnlyError(HttpResponseMessage r, string key)
    {
        Assert.Equal(400, (int)r.StatusCode);
        return (string)(await Body(r))[key]!.AsArray().Single()!;
    }

    [Theory]
    [InlineData("questionnaire-types", "QuestionnaireType")]
    [InlineData("questionnaires", "Questionnaire")]
    [InlineData("battery-types", "BatteryType")]
    [InlineData("batteries", "Battery")]
    public async Task Unknown_id_returns_drf_404_for_get_and_delete(string resource, string model)
    {
        foreach (var r in new[]
                 {
                     await Client.GetAsync($"/api/{resource}/{Unknown}/"),
                     await Client.DeleteAsync($"/api/{resource}/{Unknown}/"),
                 })
        {
            Assert.Equal(404, (int)r.StatusCode);
            Assert.True(JsonEquals(await Body(r), $$"""{"detail": "No {{model}} matches the given query."}"""));
        }
    }

    [Theory]
    [InlineData("questionnaire-types")]
    [InlineData("questionnaires")]
    [InlineData("battery-types")]
    public async Task Patch_unknown_id_returns_404(string resource) =>
        Assert.Equal(404, (int)(await Patch($"/api/{resource}/{Unknown}/", new { name = "x" })).StatusCode);

    [Theory]
    [InlineData("/api/questionnaires/not-a-guid/")]
    [InlineData("/api/battery-types/not-a-guid/")]
    [InlineData("/api/batteries/not-a-guid/")]
    [InlineData("/api/batteries/by-token/not-a-guid/")]
    [InlineData("/api/questionnaires/by-token/not-a-guid/prior-answers/")]
    public async Task Non_guid_ids_return_404(string url) =>
        Assert.Equal(404, (int)(await Client.GetAsync(url)).StatusCode);

    [Fact]
    public async Task Patch_questionnaire_null_type_returns_400()
    {
        var type = await Seed(NewType());
        var q = await Seed(new Questionnaire { QuestionnaireTypeId = type.Id });
        var r = await PatchJson($"/api/questionnaires/{q.Id}/", """{"questionnaireTypeId": null}""");
        Assert.Equal("This field may not be null.", await OnlyError(r, "questionnaireTypeId"));
    }

    [Fact]
    public async Task Patch_questionnaire_moves_to_other_type_and_sets_answers_and_metrics()
    {
        var a = await Seed(NewType("A"));
        var b = await Seed(NewType("B"));
        var q = await Seed(new Questionnaire { QuestionnaireTypeId = a.Id });

        var r = await Patch($"/api/questionnaires/{q.Id}/",
            new { questionnaireTypeId = b.Id, answers = new { q1 = "x" }, metrics = new { score = 3 } });

        Assert.Equal(200, (int)r.StatusCode);
        var body = await Body(r);
        Assert.Equal(b.Id.ToString(), (string?)body["questionnaireTypeId"]);
        Assert.Equal("B", (string?)body["questionnaireType"]!["title"]);
        Assert.True(JsonEquals(body["answers"], """{"q1": "x"}"""));
        Assert.True(JsonEquals(body["metrics"], """{"score": 3}"""));
    }

    [Fact]
    public async Task Questionnaire_name_is_trimmed_and_length_checked()
    {
        var type = await Seed(NewType());
        var ok = await Body(await Client.PostAsJsonAsync("/api/questionnaires/",
            new { questionnaireTypeId = type.Id, name = "  Alice  " }));
        Assert.Equal("Alice", (string?)ok["name"]);

        var tooLong = await Client.PostAsJsonAsync("/api/questionnaires/",
            new { questionnaireTypeId = type.Id, name = new string('n', 256) });
        Assert.Equal("Ensure this field has no more than 255 characters.", await OnlyError(tooLong, "name"));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"answers": null, "metrics": null}""")]
    public async Task Submit_without_answers_stores_empty_objects(string payload)
    {
        var type = await Seed(NewType());
        var q = await Seed(new Questionnaire { QuestionnaireTypeId = type.Id, AnswersJson = """{"old": 1}""" });

        var r = await PatchJson($"/api/questionnaires/by-token/{q.ShareToken}/submit/", payload);

        Assert.Equal(200, (int)r.StatusCode);
        var body = await Body(r);
        Assert.True(JsonEquals(body["answers"], "{}"));
        Assert.True(JsonEquals(body["metrics"], "{}"));
        Assert.NotNull(body["submittedAt"]);
        Assert.Equal((string?)body["submittedAt"], (string?)body["updatedAt"]);
    }

    [Fact]
    public async Task Snapshot_keeps_the_survey_as_it_was_at_submit_time()
    {
        var type = await Seed(NewType(json: """{"pages": [{"name": "v1"}]}"""));
        var q = await Seed(new Questionnaire { QuestionnaireTypeId = type.Id });
        await Patch($"/api/questionnaires/by-token/{q.ShareToken}/submit/", new { answers = new { q1 = "a" } });

        await Patch($"/api/questionnaire-types/{type.Id}/", new { questionnaireJson = new { pages = new[] { new { name = "v2" } } } });

        var body = await Body(await Client.GetAsync($"/api/questionnaires/{q.Id}/"));
        Assert.True(JsonEquals(body["surveyJsonSnapshot"], """{"pages": [{"name": "v1"}]}"""));
        Assert.True(JsonEquals(body["questionnaireType"]!["questionnaireJson"], """{"pages": [{"name": "v2"}]}"""));
    }

    [Fact]
    public async Task Prior_answers_ignore_other_types()
    {
        var mine = await Seed(NewType("Mine"));
        var other = await Seed(NewType("Other"));
        await Seed(new Questionnaire
        {
            QuestionnaireTypeId = other.Id, AnswersJson = """{"q1": "other"}""", SubmittedAt = Clock.UtcNow(),
        });
        var current = await Seed(new Questionnaire { QuestionnaireTypeId = mine.Id });

        var body = await Body(await Client.GetAsync($"/api/questionnaires/by-token/{current.ShareToken}/prior-answers/"));
        Assert.True(JsonEquals(body, """{"answers": {}}"""));
    }

    [Fact]
    public async Task Prior_answers_unknown_token_returns_404() =>
        Assert.Equal(404, (int)(await Client.GetAsync($"/api/questionnaires/by-token/{Unknown}/prior-answers/")).StatusCode);

    [Fact]
    public async Task Lists_are_newest_first()
    {
        var type = await Seed(NewType());
        var q1 = await Seed(new Questionnaire { QuestionnaireTypeId = type.Id, Name = "first" });
        var q2 = await Seed(new Questionnaire { QuestionnaireTypeId = type.Id, Name = "second" });
        var bt = await Seed(new BatteryType { Title = "BT" });
        var b1 = await Seed(new Battery { BatteryTypeId = bt.Id, Name = "first" });
        var b2 = await Seed(new Battery { BatteryTypeId = bt.Id, Name = "second" });

        var qs = (await Body(await Client.GetAsync("/api/questionnaires/"))).AsArray();
        Assert.Equal([q2.Id.ToString(), q1.Id.ToString()], qs.Select(x => (string)x!["id"]!));
        var bs = (await Body(await Client.GetAsync("/api/batteries/"))).AsArray();
        Assert.Equal([b2.Id.ToString(), b1.Id.ToString()], bs.Select(x => (string)x!["id"]!));
    }

    [Fact]
    public async Task Battery_with_repeated_type_gets_one_slot_per_entry()
    {
        var type = await Seed(NewType("Repeat"));
        var bt = await Seed(new BatteryType { Title = "BT", QuestionnaireTypeIds = $"[\"{type.Id}\", \"{type.Id}\"]" });

        var r = await Client.PostAsJsonAsync("/api/batteries/", new { battery_type = bt.Id });

        Assert.Equal(201, (int)r.StatusCode);
        var slots = (await Body(r))["questionnaires"]!.AsArray();
        Assert.Equal([0, 1], slots.Select(s => (int)s!["order"]!));
        Assert.All(slots, s => Assert.Equal("Repeat", (string?)s!["questionnaireTypeName"]));
        Assert.NotEqual((string?)slots[0]!["shareToken"], (string?)slots[1]!["shareToken"]);
    }

    [Fact]
    public async Task Battery_with_non_uuid_type_entry_returns_400_and_writes_nothing()
    {
        var bt = await Seed(new BatteryType { Title = "BT", QuestionnaireTypeIds = "[5]" });

        var r = await Client.PostAsJsonAsync("/api/batteries/", new { battery_type = bt.Id });

        Assert.Equal("\"5\" is not a valid UUID.", await OnlyError(r, "questionnaireTypeIds"));
        await using var db = Db();
        Assert.Equal(0, await db.Batteries.CountAsync());
    }

    [Theory]
    [InlineData("""{"name": null}""", "")]
    [InlineData("""{"name": "  Ward 3  "}""", "Ward 3")]
    public async Task Battery_name_null_or_padded(string extra, string expected)
    {
        var bt = await Seed(new BatteryType { Title = "BT" });
        var payload = extra.Replace("{", $"{{\"battery_type\": \"{bt.Id}\", ");

        var r = await PostJson("/api/batteries/", payload);

        Assert.Equal(201, (int)r.StatusCode);
        Assert.Equal(expected, (string?)(await Body(r))["name"]);
    }

    [Fact]
    public async Task Battery_type_description_allows_blank_long_and_null()
    {
        var created = await Body(await Client.PostAsJsonAsync("/api/battery-types/", new { title = "BT", description = "" }));
        Assert.Equal("", (string?)created["description"]);
        var id = (string)created["id"]!;

        var longText = new string('d', 5000);
        var patched = await Body(await Patch($"/api/battery-types/{id}/", new { description = longText }));
        Assert.Equal(longText, (string?)patched["description"]);

        var cleared = await Body(await PatchJson($"/api/battery-types/{id}/", """{"description": null}"""));
        Assert.Null(cleared["description"]);
        Assert.Equal("BT", (string?)cleared["title"]);
    }

    [Fact]
    public async Task Battery_type_title_too_long_returns_400()
    {
        var r = await Client.PostAsJsonAsync("/api/battery-types/", new { title = new string('t', 256) });
        Assert.Equal("Ensure this field has no more than 255 characters.", await OnlyError(r, "title"));
    }

    [Fact]
    public async Task Cors_does_not_allow_unknown_origin()
    {
        var req = new HttpRequestMessage(HttpMethod.Options, "/api/questionnaire-types/");
        req.Headers.Add("Origin", "http://evil.example");
        req.Headers.Add("Access-Control-Request-Method", "PATCH");
        var r = await Client.SendAsync(req);
        Assert.False(r.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Synchronous_save_changes_also_stamps_times()
    {
        var type = NewType();
        await using (var db = Db())
        {
            db.Add(type);
            db.SaveChanges();
        }
        Assert.NotEqual(default, type.CreatedAt);
        Assert.Equal(type.CreatedAt, type.UpdatedAt);
        await using var check = Db();
        Assert.Equal(type.CreatedAt, (await check.QuestionnaireTypes.SingleAsync()).CreatedAt);
    }
}
