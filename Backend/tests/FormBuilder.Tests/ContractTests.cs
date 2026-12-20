using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Data;

namespace FormBuilder.Tests;

// Cross-resource edge cases of the API contract that the per-resource test files do not pin down.
public class ContractTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string Unknown = "6b0f5e8e-3c1a-4a52-9d55-1c2f1e7b9a10";

    private Task<HttpResponseMessage> PatchJson(string url, string json) =>
        Client.PatchAsync(url, new StringContent(json, Encoding.UTF8, "application/json"));

    private static async Task<string> OnlyError(HttpResponseMessage r, string key) =>
        (string)(await Errors(r))[key]!.AsArray().Single()!;

    [Theory]
    [InlineData("form-types", "Form type")]
    [InlineData("forms", "Form")]
    [InlineData("battery-types", "Battery type")]
    [InlineData("batteries", "Battery")]
    public async Task Unknown_id_returns_404_problem_for_get_and_delete(string resource, string model)
    {
        foreach (var r in new[]
                 {
                     await Client.GetAsync($"/api/{resource}/{Unknown}"),
                     await Client.DeleteAsync($"/api/{resource}/{Unknown}"),
                 })
        {
            await AssertProblem(r, 404, $"{model} not found.");
        }
    }

    [Theory]
    [InlineData("form-types")]
    [InlineData("forms")]
    [InlineData("battery-types")]
    public async Task Patch_unknown_id_returns_404(string resource) =>
        Assert.Equal(404, (int)(await Patch($"/api/{resource}/{Unknown}", new { name = "x" })).StatusCode);

    [Theory]
    [InlineData("/api/forms/not-a-guid")]
    [InlineData("/api/battery-types/not-a-guid")]
    [InlineData("/api/batteries/not-a-guid")]
    [InlineData($"{Public}/batteries/by-token/not-a-guid")]
    [InlineData($"{Public}/forms/by-token/not-a-guid/prior-answers")]
    public async Task Non_guid_ids_return_404(string url) =>
        Assert.Equal(404, (int)(await Client.GetAsync(url)).StatusCode);

    [Fact]
    public async Task Patch_form_null_type_keeps_the_type()
    {
        var type = await Seed(NewType());
        var q = await Seed(new Form { FormTypeId = type.Id });
        var r = await PatchJson($"/api/forms/{q.Id}", """{"formTypeId": null}""");
        Assert.Equal(200, (int)r.StatusCode);
        Assert.Equal(type.Id.ToString(), (string?)(await Body(r))["formTypeId"]);
    }

    [Fact]
    public async Task Patch_form_moves_to_other_type_and_sets_answers_and_metrics()
    {
        var a = await Seed(NewType("A"));
        var b = await Seed(NewType("B"));
        var q = await Seed(new Form { FormTypeId = a.Id });

        var r = await Patch($"/api/forms/{q.Id}",
            new { formTypeId = b.Id, answers = new { q1 = "x" }, metrics = new { score = 3 } });

        Assert.Equal(200, (int)r.StatusCode);
        var body = await Body(r);
        Assert.Equal(b.Id.ToString(), (string?)body["formTypeId"]);
        Assert.Equal("B", (string?)body["formType"]!["title"]);
        Assert.True(JsonEquals(body["answers"], """{"q1": "x"}"""));
        Assert.True(JsonEquals(body["metrics"], """{"score": 3}"""));
    }

    [Fact]
    public async Task Form_name_is_trimmed_and_length_checked()
    {
        var type = await Seed(NewType());
        var ok = await Body(await Client.PostAsJsonAsync("/api/forms",
            new { formTypeId = type.Id, name = "  Alice  " }));
        Assert.Equal("Alice", (string?)ok["name"]);

        var tooLong = await Client.PostAsJsonAsync("/api/forms",
            new { formTypeId = type.Id, name = new string('n', 256) });
        Assert.Equal("The field Name must be a string or array type with a maximum length of '255'.", await OnlyError(tooLong, "name"));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"answers": null, "metrics": null}""")]
    public async Task Submit_without_answers_stores_empty_objects(string payload)
    {
        var type = await Seed(NewType());
        var q = await Seed(new Form { FormTypeId = type.Id, AnswersJson = """{"old": 1}""" });

        var r = await PatchJson($"{Public}/forms/by-token/{q.ShareToken}/submit", payload);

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
        var q = await Seed(new Form { FormTypeId = type.Id });
        await Patch($"{Public}/forms/by-token/{q.ShareToken}/submit", new { answers = new { q1 = "a" } });

        await Patch($"/api/form-types/{type.Id}", new { formJson = new { pages = new[] { new { name = "v2" } } } });

        var body = await Body(await Client.GetAsync($"/api/forms/{q.Id}"));
        Assert.True(JsonEquals(body["surveyJsonSnapshot"], """{"pages": [{"name": "v1"}]}"""));
        Assert.True(JsonEquals(body["formType"]!["formJson"], """{"pages": [{"name": "v2"}]}"""));
    }

    [Fact]
    public async Task Prior_answers_ignore_other_types()
    {
        var mine = await Seed(NewType("Mine"));
        var other = await Seed(NewType("Other"));
        await Seed(new Form
        {
            FormTypeId = other.Id, AnswersJson = """{"q1": "other"}""", SubmittedAt = TimeProvider.System.GetUtcNowMicros(),
        });
        var current = await Seed(new Form { FormTypeId = mine.Id });

        var body = await Body(await Client.GetAsync($"{Public}/forms/by-token/{current.ShareToken}/prior-answers"));
        Assert.True(JsonEquals(body, """{"answers": {}}"""));
    }

    [Fact]
    public async Task Prior_answers_unknown_token_returns_404() =>
        Assert.Equal(404, (int)(await Client.GetAsync($"{Public}/forms/by-token/{Unknown}/prior-answers")).StatusCode);

    [Fact]
    public async Task Lists_are_newest_first()
    {
        var type = await Seed(NewType());
        var q1 = await Seed(new Form { FormTypeId = type.Id, Name = "first" });
        var q2 = await Seed(new Form { FormTypeId = type.Id, Name = "second" });
        var bt = await Seed(new BatteryType { Title = "BT" });
        var b1 = await Seed(new Battery { BatteryTypeId = bt.Id, Name = "first" });
        var b2 = await Seed(new Battery { BatteryTypeId = bt.Id, Name = "second" });

        var qs = (await Rows(await Client.GetAsync("/api/forms")));
        Assert.Equal([q2.Id.ToString(), q1.Id.ToString()], qs.Select(x => (string)x!["id"]!));
        var bs = (await Rows(await Client.GetAsync("/api/batteries")));
        Assert.Equal([b2.Id.ToString(), b1.Id.ToString()], bs.Select(x => (string)x!["id"]!));
    }

    [Fact]
    public async Task Battery_with_repeated_type_gets_one_slot_per_entry()
    {
        var type = await Seed(NewType("Repeat"));
        var bt = await Seed(new BatteryType { Title = "BT", FormTypeIds = [type.Id, type.Id] });

        var r = await Client.PostAsJsonAsync("/api/batteries", new { batteryTypeId = bt.Id });

        Assert.Equal(201, (int)r.StatusCode);
        var slots = (await Body(r))["forms"]!.AsArray();
        Assert.Equal([0, 1], slots.Select(s => (int)s!["order"]!));
        Assert.All(slots, s => Assert.Equal("Repeat", (string?)s!["formTypeName"]));
        Assert.NotEqual((string?)slots[0]!["shareToken"], (string?)slots[1]!["shareToken"]);
    }

    [Theory]
    [InlineData("""{"name": null}""", "")]
    [InlineData("""{"name": "  Ward 3  "}""", "Ward 3")]
    public async Task Battery_name_null_or_padded(string extra, string expected)
    {
        var bt = await Seed(new BatteryType { Title = "BT" });
        var payload = extra.Replace("{", $"{{\"batteryTypeId\": \"{bt.Id}\", ");

        var r = await PostJson("/api/batteries", payload);

        Assert.Equal(201, (int)r.StatusCode);
        Assert.Equal(expected, (string?)(await Body(r))["name"]);
    }

    [Fact]
    public async Task Battery_type_description_blank_clears_and_null_keeps()
    {
        var created = await Body(await Client.PostAsJsonAsync("/api/battery-types", new { title = "BT", description = "  " }));
        Assert.Null(created["description"]);
        var id = (string)created["id"]!;

        var longText = new string('d', 5000);
        var patched = await Body(await Patch($"/api/battery-types/{id}", new { description = $" {longText} " }));
        Assert.Equal(longText, (string?)patched["description"]);

        var kept = await Body(await PatchJson($"/api/battery-types/{id}", """{"description": null}"""));
        Assert.Equal(longText, (string?)kept["description"]);

        var cleared = await Body(await PatchJson($"/api/battery-types/{id}", """{"description": ""}"""));
        Assert.Null(cleared["description"]);
        Assert.Equal("BT", (string?)cleared["title"]);
    }

    [Fact]
    public async Task Battery_type_title_too_long_returns_400()
    {
        var r = await Client.PostAsJsonAsync("/api/battery-types", new { title = new string('t', 256) });
        Assert.Equal("The field Title must be a string or array type with a maximum length of '255'.", await OnlyError(r, "title"));
    }

    [Fact]
    public async Task Cors_does_not_allow_unknown_origin()
    {
        var req = new HttpRequestMessage(HttpMethod.Options, "/api/form-types");
        req.Headers.Add("Origin", "http://evil.example");
        req.Headers.Add("Access-Control-Request-Method", "PATCH");
        var r = await Client.SendAsync(req);
        Assert.False(r.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Synchronous_save_changes_also_stamps_times()
    {
        var type = NewType();
        type.TenantId = PostgresFixture.TenantId;
        await using (var db = Db())
        {
            db.Add(type);
            db.SaveChanges();
        }
        Assert.NotEqual(default, type.CreatedAt);
        Assert.Equal(type.CreatedAt, type.UpdatedAt);
        await using var check = Db();
        Assert.Equal(type.CreatedAt, (await check.FormTypes.SingleAsync()).CreatedAt);
    }

    // Controller actions answer as the Minimal API endpoints did: a value that cannot be read is
    // a plain 400, and a broken rule a validation problem keyed by the JSON name.
    [Theory]
    [InlineData("{not json")]
    [InlineData("")]
    [InlineData("""{"title": 5}""")]
    [InlineData("""{"title": "T", "formTypeIds": ["x"]}""")]
    public async Task A_body_that_cannot_be_read_is_a_plain_400(string json) =>
        await AssertUnreadableBody(await PostJson("/api/battery-types", json));

    [Fact]
    public async Task Auth_actions_answer_an_unreadable_body_as_form_actions_do() =>
        await AssertUnreadableBody(await Client.PatchAsync("/api/auth/tenant",
            new StringContent("{not json", System.Text.Encoding.UTF8, "application/json")));

    // As under Minimal APIs: any JSON type is read, and anything else is a 415 problem. The
    // document lists only application/json (ApiControllers), which does not change what is read.
    [Theory]
    [InlineData("application/json; charset=utf-8", 201)]
    [InlineData("application/merge-patch+json", 201)]
    [InlineData("text/plain", 415)]
    public async Task A_body_is_read_by_its_content_type(string type, int status)
    {
        var content = new StringContent("""{"title": "T", "formTypeIds": []}""");
        content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(type);
        var r = await Client.PostAsync("/api/battery-types", content);

        Assert.Equal(status, (int)r.StatusCode);
        if (status == 415) Assert.Equal("application/problem+json", r.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task A_query_that_cannot_be_read_is_a_plain_400_and_a_broken_rule_names_its_field()
    {
        await AssertUnreadableBody(await Client.GetAsync("/api/battery-types?page=abc"));

        var r = await Client.GetAsync("/api/battery-types?page=0&sort=bad");
        Assert.Equal("The field Page must be between 1 and 1000000.", await OnlyError(r, "page"));
        Assert.Equal("Sort by one of: createdAt, updatedAt, title. Put \"-\" in front for descending order.", await OnlyError(r, "sort"));
        Assert.Equal("The Title field is required.", await OnlyError(await PostJson("/api/battery-types", "{}"), "title"));
    }

    [Fact]
    public async Task Malformed_json_and_unknown_routes_return_problems()
    {
        var bad = await Client.PostAsync("/api/form-types",
            new StringContent("{not json", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(400, (int)bad.StatusCode);
        Assert.Equal("application/problem+json", bad.Content.Headers.ContentType?.MediaType);

        var missing = await Client.GetAsync("/api/nothing-here");
        Assert.Equal(404, (int)missing.StatusCode);
        Assert.Equal("application/problem+json", missing.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Openapi_document_lists_named_operations_and_problem_responses()
    {
        var doc = await Body(await Client.GetAsync("/openapi/v1.json"));
        var operations = doc["paths"]!.AsObject()
            .SelectMany(path => path.Value!.AsObject().Select(op => op.Value!))
            .ToList();

        var ids = operations.Select(op => (string?)op["operationId"]).ToHashSet();
        Assert.Contains("CreateForm", ids);
        Assert.Contains("SubmitForm", ids);
        Assert.Contains("GetBatteryByToken", ids);
        Assert.DoesNotContain(null, ids);

        var submit = operations.Single(op => (string?)op["operationId"] == "SubmitForm");
        Assert.Equal(["200", "400", "404", "409"], submit["responses"]!.AsObject().Select(r => r.Key).Order());
        Assert.Contains("application/problem+json", submit["responses"]!["409"]!["content"]!.AsObject().Select(c => c.Key));
    }

    // `just api-types` writes one document per API to Backend/openapi/. This fails when a contract
    // change was made without regenerating it.
    [Theory]
    [InlineData("FormBuilder.FormApi")]
    [InlineData("FormBuilder.AuthApi")]
    public async Task Openapi_document_matches_the_committed_file(string api)
    {
        var live = (await Body(await Document(api))).AsObject();
        live.Remove("servers");
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir.FullName, "openapi", $"{api}.json"))) dir = dir.Parent!;
        var committed = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(dir.FullName, "openapi", $"{api}.json")))!;

        // Names each operation whose route, id, parameters, body or responses changed.
        var now = Operations(live);
        var before = Operations(committed);
        Assert.Empty(now.Keys.Union(before.Keys)
            .Where(key => !JsonNode.DeepEquals(now.GetValueOrDefault(key), before.GetValueOrDefault(key)))
            .Select(key => $"{key} ({(string?)(now.GetValueOrDefault(key) ?? before[key])!["operationId"]})"));
        Assert.True(JsonNode.DeepEquals(live, committed),
            $"Backend/openapi/{api}.json is out of date. Run `just api-types` and commit the result.");
    }

    private static Dictionary<string, JsonNode?> Operations(JsonNode doc) =>
        doc["paths"]!.AsObject()
            .SelectMany(path => path.Value!.AsObject().Select(op => (Key: $"{op.Key.ToUpperInvariant()} {path.Key}", op.Value)))
            .ToDictionary(x => x.Key, x => x.Value);

    // Both APIs serve /openapi/v1.json on their own address; the proxy shows neither.
    private Task<HttpResponseMessage> Document(string api) =>
        (api == "FormBuilder.AuthApi" ? Fx.Hosts.Auth.CreateClient() : Fx.Hosts.Form.CreateClient()).GetAsync("/openapi/v1.json");

    // The frontend types are generated from this document, so every schema must
    // say what it holds.
    [Theory]
    [InlineData("FormBuilder.FormApi")]
    [InlineData("FormBuilder.AuthApi")]
    public async Task Openapi_document_schemas_are_typed_for_generated_clients(string api)
    {
        var schemas = (await Body(await Document(api)))["components"]!["schemas"]!;

        var untyped = new List<string>();
        var unions = new List<string>();
        foreach (var (name, schema) in schemas.AsObject())
        {
            if (schema!["type"] is null) untyped.Add(name);
            foreach (var (prop, value) in schema["properties"]?.AsObject() ?? [])
            {
                var types = value!["type"] is JsonArray a ? a.Select(t => (string?)t).ToList() : [(string?)value["type"]];
                if (value["type"] is null && value["$ref"] is null) untyped.Add($"{name}.{prop}");
                if (types.Contains("integer") && types.Contains("string")) unions.Add($"{name}.{prop}");
            }
        }
        Assert.Empty(untyped);
        Assert.Empty(unions);
        Assert.DoesNotContain(schemas.AsObject(), s => s.Key.StartsWith("AnonymousType"));
    }

    [Fact]
    public async Task Openapi_document_types_id_lists_and_optional_fields()
    {
        var schemas = (await Body(await Document("FormBuilder.FormApi")))["components"]!["schemas"]!;

        var ids = schemas["BatteryTypeDto"]!["properties"]!["formTypeIds"]!;
        Assert.Equal("array", (string?)ids["type"]);
        Assert.Equal("uuid", (string?)ids["items"]!["format"]);

        Assert.Null(schemas["UpdateFormTypeRequest"]!["required"]);
        Assert.Equal(["title"], schemas["CreateFormTypeRequest"]!["required"]!.AsArray().Select(r => (string?)r));
    }
}
