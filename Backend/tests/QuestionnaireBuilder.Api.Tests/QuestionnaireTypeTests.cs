using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace QuestionnaireBuilder.Api.Tests;

public class QuestionnaireTypeTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string List = "/api/questionnaire-types/";
    private static string Detail(Guid id) => $"/api/questionnaire-types/{id}/";

    [Fact]
    public async Task List_empty()
    {
        var r = await Client.GetAsync(List);
        Assert.Equal(200, (int)r.StatusCode);
        Assert.Equal("[]", (await Body(r)).ToJsonString());
    }

    [Fact]
    public async Task List_contains_created_newest_first()
    {
        await Seed(NewType("First"));
        await Seed(NewType("Second"));
        var body = (await Body(await Client.GetAsync(List))).AsArray();
        Assert.Equal(["Second", "First"], body.Select(x => (string)x!["title"]!));
    }

    [Theory]
    [InlineData("/api/questionnaire-types/")]
    [InlineData("/api/questionnaire-types")]
    public async Task Trailing_slash_is_optional(string url) =>
        Assert.Equal(200, (int)(await Client.GetAsync(url)).StatusCode);

    [Fact]
    public async Task Create_valid_returns_exact_fields_in_drf_order()
    {
        var r = await Client.PostAsJsonAsync(List, new { title = "New Survey", questionnaireJson = new { pages = Array.Empty<object>() } });
        Assert.Equal(201, (int)r.StatusCode);
        var body = (await Body(r)).AsObject();
        Assert.Equal(["id", "title", "questionnaireJson", "createdAt", "updatedAt"], body.Select(p => p.Key));
        Assert.Equal("New Survey", (string?)body["title"]);
        Assert.Matches(new Regex(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d{6})?Z$"), (string)body["createdAt"]!);
        await using var db = Db();
        Assert.Equal(1, await db.QuestionnaireTypes.CountAsync());
    }

    [Fact]
    public async Task Create_stores_questionnaire_json()
    {
        var r = await Client.PostAsJsonAsync(List, new { title = "Survey", questionnaireJson = new { pages = new[] { new { elements = Array.Empty<object>() } } } });
        var id = Guid.Parse((string)(await Body(r))["id"]!);
        await using var db = Db();
        Assert.True(JsonEquals((await db.QuestionnaireTypes.SingleAsync(x => x.Id == id)).QuestionnaireJson, """{"pages": [{"elements": []}]}"""));
    }

    [Fact]
    public async Task Create_without_questionnaire_json_defaults_to_empty_object()
    {
        var body = await Body(await Client.PostAsJsonAsync(List, new { title = "Camel" }));
        Assert.True(JsonEquals(body["questionnaireJson"], "{}"));
        Assert.Null(body["recipientJson"]);
    }

    [Fact]
    public async Task Create_ignores_read_only_fields()
    {
        var id = Guid.NewGuid();
        var body = await Body(await Client.PostAsJsonAsync(List, new { id, title = "T", createdAt = "2000-01-01T00:00:00Z" }));
        Assert.NotEqual(id.ToString(), (string?)body["id"]);
        Assert.DoesNotContain("2000", (string)body["createdAt"]!);
    }

    [Fact]
    public async Task Create_keeps_recipient_page()
    {
        const string json = """{"pages": [{"name": "recipient_page", "elements": [{"type": "radiogroup", "name": "recipient__respondent_type", "title": "Who?", "isRequired": true, "choices": []}]}]}""";
        var r = await Client.PostAsJsonAsync(List, new { title = "With recipient", questionnaireJson = JsonNode.Parse(json) });
        Assert.Equal(201, (int)r.StatusCode);
        Assert.True(JsonEquals((await Body(r))["questionnaireJson"], json));
    }

    [Theory]
    [InlineData("{}", "This field is required.")]
    [InlineData("""{"title": ""}""", "This field may not be blank.")]
    [InlineData("""{"title": "   "}""", "This field may not be blank.")]
    [InlineData("""{"title": null}""", "This field may not be null.")]
    [InlineData("""{"title": ["x"]}""", "Not a valid string.")]
    public async Task Create_invalid_title_returns_drf_error(string payload, string message)
    {
        var r = await Client.PostAsync(List, new StringContent(payload, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(400, (int)r.StatusCode);
        Assert.Equal(message, (string?)(await Body(r))["title"]![0]);
    }

    [Fact]
    public async Task Create_title_too_long_returns_400()
    {
        var r = await Client.PostAsJsonAsync(List, new { title = new string('x', 256) });
        Assert.Equal(400, (int)r.StatusCode);
        Assert.Equal("Ensure this field has no more than 255 characters.", (string?)(await Body(r))["title"]![0]);
    }

    [Fact]
    public async Task Create_null_questionnaire_json_returns_400()
    {
        var r = await Client.PostAsJsonAsync(List, new { title = "T", questionnaireJson = (object?)null });
        Assert.Equal(400, (int)r.StatusCode);
        Assert.NotNull((await Body(r))["questionnaireJson"]);
    }

    [Fact]
    public async Task Create_trims_title()
    {
        var body = await Body(await Client.PostAsJsonAsync(List, new { title = "  Padded  " }));
        Assert.Equal("Padded", (string?)body["title"]);
    }

    [Fact]
    public async Task Retrieve_returns_200()
    {
        var t = await Seed(NewType());
        var body = await Body(await Client.GetAsync(Detail(t.Id)));
        Assert.Equal(t.Id.ToString(), (string?)body["id"]);
        Assert.True(JsonEquals(body["questionnaireJson"], t.QuestionnaireJson));
    }

    [Fact]
    public async Task Retrieve_not_found_returns_drf_detail()
    {
        var r = await Client.GetAsync(Detail(Guid.NewGuid()));
        Assert.Equal(404, (int)r.StatusCode);
        Assert.Equal("No QuestionnaireType matches the given query.", (string?)(await Body(r))["detail"]);
    }

    [Fact]
    public async Task Retrieve_invalid_id_returns_404() =>
        Assert.Equal(404, (int)(await Client.GetAsync("/api/questionnaire-types/not-a-uuid/")).StatusCode);

    [Fact]
    public async Task Patch_title_only_keeps_json_and_bumps_updated_at()
    {
        var t = await Seed(NewType());
        var r = await Patch(Detail(t.Id), new { title = "Patched" });
        Assert.Equal(200, (int)r.StatusCode);
        await using var db = Db();
        var saved = await db.QuestionnaireTypes.SingleAsync();
        Assert.Equal("Patched", saved.Title);
        Assert.True(JsonEquals(saved.QuestionnaireJson, t.QuestionnaireJson));
        Assert.True(saved.UpdatedAt > t.UpdatedAt);
        Assert.Equal(t.CreatedAt, saved.CreatedAt);
    }

    [Fact]
    public async Task Patch_questionnaire_json()
    {
        var t = await Seed(NewType());
        const string json = """{"pages": [{"name": "recipient_page", "elements": []}, {"name": "page1", "elements": [{"type": "checkbox", "name": "q2"}]}]}""";
        Assert.Equal(200, (int)(await Patch(Detail(t.Id), new { questionnaireJson = JsonNode.Parse(json) })).StatusCode);
        await using var db = Db();
        Assert.True(JsonEquals((await db.QuestionnaireTypes.SingleAsync()).QuestionnaireJson, json));
    }

    [Fact]
    public async Task Patch_blank_title_returns_400()
    {
        var t = await Seed(NewType());
        Assert.Equal(400, (int)(await Patch(Detail(t.Id), new { title = "" })).StatusCode);
    }

    [Fact]
    public async Task Patch_unknown_returns_404() =>
        Assert.Equal(404, (int)(await Patch(Detail(Guid.NewGuid()), new { title = "x" })).StatusCode);

    [Fact]
    public async Task Put_not_allowed()
    {
        var t = await Seed(NewType());
        Assert.Equal(405, (int)(await Client.PutAsJsonAsync(Detail(t.Id), new { title = "No PUT" })).StatusCode);
    }

    [Fact]
    public async Task Delete_removes_type_and_cascades_to_instances()
    {
        var t = await Seed(NewType());
        await Seed(new Data.Questionnaire { QuestionnaireTypeId = t.Id });
        Assert.Equal(204, (int)(await Client.DeleteAsync(Detail(t.Id))).StatusCode);
        await using var db = Db();
        Assert.False(await db.QuestionnaireTypes.AnyAsync());
        Assert.False(await db.Questionnaires.AnyAsync());
    }

    [Fact]
    public async Task Delete_unknown_returns_404() =>
        Assert.Equal(404, (int)(await Client.DeleteAsync(Detail(Guid.NewGuid()))).StatusCode);

    private async Task<HttpResponseMessage> Preflight(string origin)
    {
        var req = new HttpRequestMessage(HttpMethod.Options, List);
        req.Headers.Add("Origin", origin);
        req.Headers.Add("Access-Control-Request-Method", "PATCH");
        return await Client.SendAsync(req);
    }

    [Fact]
    public async Task Cors_allows_the_angular_dev_origin()
    {
        var r = await Preflight("http://localhost:4200");
        Assert.Equal("http://localhost:4200", r.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    // The React dev server ran on :5173. It is gone, so the default no longer allows it.
    [Fact]
    public async Task Cors_rejects_the_old_vite_origin() =>
        Assert.False((await Preflight("http://localhost:5173")).Headers.Contains("Access-Control-Allow-Origin"));
}
