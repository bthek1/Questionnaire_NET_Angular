using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.Api.Tests;

public class FormTypeTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string List = "/api/form-types/";
    private static string Detail(Guid id) => $"/api/form-types/{id}/";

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
    [InlineData("/api/form-types/")]
    [InlineData("/api/form-types")]
    public async Task Trailing_slash_is_optional(string url) =>
        Assert.Equal(200, (int)(await Client.GetAsync(url)).StatusCode);

    [Fact]
    public async Task Create_valid_returns_exact_fields_in_order()
    {
        var r = await Client.PostAsJsonAsync(List, new { title = "New Survey", formJson = new { pages = Array.Empty<object>() } });
        Assert.Equal(201, (int)r.StatusCode);
        var body = (await Body(r)).AsObject();
        Assert.Equal(["id", "title", "formJson", "createdAt", "updatedAt"], body.Select(p => p.Key));
        Assert.Equal("New Survey", (string?)body["title"]);
        Assert.Matches(new Regex(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d{1,6})?Z$"), (string)body["createdAt"]!);
        await using var db = Db();
        Assert.Equal(1, await db.FormTypes.CountAsync());
    }

    [Fact]
    public async Task Create_stores_form_json()
    {
        var r = await Client.PostAsJsonAsync(List, new { title = "Survey", formJson = new { pages = new[] { new { elements = Array.Empty<object>() } } } });
        var id = Guid.Parse((string)(await Body(r))["id"]!);
        await using var db = Db();
        Assert.True(JsonEquals((await db.FormTypes.SingleAsync(x => x.Id == id)).FormJson, """{"pages": [{"elements": []}]}"""));
    }

    [Fact]
    public async Task Create_without_form_json_defaults_to_empty_object()
    {
        var body = await Body(await Client.PostAsJsonAsync(List, new { title = "Camel" }));
        Assert.True(JsonEquals(body["formJson"], "{}"));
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
        var r = await Client.PostAsJsonAsync(List, new { title = "With recipient", formJson = JsonNode.Parse(json) });
        Assert.Equal(201, (int)r.StatusCode);
        Assert.True(JsonEquals((await Body(r))["formJson"], json));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"title": ""}""")]
    [InlineData("""{"title": "   "}""")]
    [InlineData("""{"title": null}""")]
    public async Task Create_missing_or_blank_title_returns_400(string payload) =>
        Assert.Equal("The Title field is required.", (string?)(await Errors(await PostJson(List, payload)))["title"]![0]);

    [Theory]
    [InlineData("""{"title": ["x"]}""")]
    [InlineData("""{"title": 42}""")]
    public async Task Create_non_string_title_returns_400(string payload) =>
        await AssertUnreadableBody(await PostJson(List, payload));

    [Fact]
    public async Task Create_title_too_long_returns_400()
    {
        var r = await Client.PostAsJsonAsync(List, new { title = new string('x', 256) });
        Assert.Equal("The field Title must be a string or array type with a maximum length of '255'.", (string?)(await Errors(r))["title"]![0]);
    }

    [Fact]
    public async Task Create_null_form_json_stores_an_empty_object()
    {
        var r = await Client.PostAsJsonAsync(List, new { title = "T", formJson = (object?)null });
        Assert.Equal(201, (int)r.StatusCode);
        Assert.True(JsonEquals((await Body(r))["formJson"], "{}"));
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
        Assert.True(JsonEquals(body["formJson"], t.FormJson));
    }

    [Fact]
    public async Task Retrieve_not_found_returns_problem()
    {
        var r = await Client.GetAsync(Detail(Guid.NewGuid()));
        await AssertProblem(r, 404, "Form type not found.");
    }

    [Fact]
    public async Task Retrieve_invalid_id_returns_404() =>
        Assert.Equal(404, (int)(await Client.GetAsync("/api/form-types/not-a-uuid/")).StatusCode);

    [Fact]
    public async Task Patch_title_only_keeps_json_and_bumps_updated_at()
    {
        var t = await Seed(NewType());
        var r = await Patch(Detail(t.Id), new { title = "Patched" });
        Assert.Equal(200, (int)r.StatusCode);
        await using var db = Db();
        var saved = await db.FormTypes.SingleAsync();
        Assert.Equal("Patched", saved.Title);
        Assert.True(JsonEquals(saved.FormJson, t.FormJson));
        Assert.True(saved.UpdatedAt > t.UpdatedAt);
        Assert.Equal(t.CreatedAt, saved.CreatedAt);
    }

    [Fact]
    public async Task Patch_form_json()
    {
        var t = await Seed(NewType());
        const string json = """{"pages": [{"name": "recipient_page", "elements": []}, {"name": "page1", "elements": [{"type": "checkbox", "name": "q2"}]}]}""";
        Assert.Equal(200, (int)(await Patch(Detail(t.Id), new { formJson = JsonNode.Parse(json) })).StatusCode);
        await using var db = Db();
        Assert.True(JsonEquals((await db.FormTypes.SingleAsync()).FormJson, json));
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
        await Seed(new Data.Form { FormTypeId = t.Id });
        Assert.Equal(204, (int)(await Client.DeleteAsync(Detail(t.Id))).StatusCode);
        await using var db = Db();
        Assert.False(await db.FormTypes.AnyAsync());
        Assert.False(await db.Forms.AnyAsync());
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

    [Fact]
    public async Task Patch_without_changes_keeps_updated_at()
    {
        var t = await Seed(NewType("Same"));
        var body = await Body(await Patch(Detail(t.Id), new { title = "Same" }));
        Assert.Equal(t.UpdatedAt, (DateTime)body["updatedAt"]!);
    }
}
