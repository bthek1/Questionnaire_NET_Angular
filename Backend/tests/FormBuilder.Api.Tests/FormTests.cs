using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

public class FormTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string List = "/api/forms";
    private static string Detail(Guid id) => $"/api/forms/{id}";
    private static string ByToken(Guid t) => $"/api/forms/by-token/{t}";
    private static string Submit(Guid t) => $"/api/forms/by-token/{t}/submit";
    private static string Prior(Guid t) => $"/api/forms/by-token/{t}/prior-answers";

    private async Task<(FormType Type, Form Q)> SeedPair(string answers = """{"q1": "Answer text"}""")
    {
        var type = await Seed(NewType());
        var q = await Seed(new Form { FormTypeId = type.Id, AnswersJson = answers });
        return (type, q);
    }

    [Fact]
    public async Task List_empty() =>
        Assert.Equal("[]", (await Body(await Client.GetAsync(List))).ToJsonString());

    [Fact]
    public async Task List_contains_instance_with_nested_type()
    {
        var (type, _) = await SeedPair();
        var body = (await Body(await Client.GetAsync(List))).AsArray();
        Assert.Single(body);
        Assert.Equal(type.Title, (string?)body[0]!["formType"]!["title"]);
    }

    [Fact]
    public async Task Create_returns_exact_fields_and_defaults()
    {
        var type = await Seed(NewType());
        var r = await Client.PostAsJsonAsync(List, new { formTypeId = type.Id });
        Assert.Equal(201, (int)r.StatusCode);
        var body = (await Body(r)).AsObject();
        Assert.Equal(
            ["id", "formTypeId", "formType", "name", "shareToken", "answers", "metrics",
             "startedAt", "submittedAt", "surveyJsonSnapshot", "isPublic", "isPublicResponse", "canBePublic", "createdAt", "updatedAt"],
            body.Select(p => p.Key));
        Assert.Null(body["startedAt"]);
        Assert.Null(body["submittedAt"]);
        Assert.Equal("", (string?)body["name"]);
        Assert.True(JsonEquals(body["answers"], "{}"));
        Assert.True(JsonEquals(body["metrics"], "{}"));
        Assert.True(JsonEquals(body["surveyJsonSnapshot"], "{}"));
        Assert.True(Guid.TryParse((string?)body["shareToken"], out _));
        await using var db = Db();
        Assert.Equal(1, await db.Forms.CountAsync(x => x.FormTypeId == type.Id));
    }

    [Fact]
    public async Task Create_accepts_name_answers_metrics_and_ignores_read_only()
    {
        var type = await Seed(NewType());
        var token = Guid.NewGuid();
        var body = await Body(await Client.PostAsJsonAsync(List, new
        {
            formTypeId = type.Id, name = "Run", answers = new { q1 = "a" }, metrics = new { total = 3 },
            shareToken = token, surveyJsonSnapshot = new { x = 1 }, submittedAt = "2020-01-01T00:00:00Z",
        }));
        Assert.Equal("Run", (string?)body["name"]);
        Assert.True(JsonEquals(body["answers"], """{"q1": "a"}"""));
        Assert.True(JsonEquals(body["metrics"], """{"total": 3}"""));
        Assert.NotEqual(token.ToString(), (string?)body["shareToken"]);
        Assert.True(JsonEquals(body["surveyJsonSnapshot"], "{}"));
        Assert.Null(body["submittedAt"]);
    }

    [Theory]
    [InlineData("{}", "The FormTypeId field is required.")]
    [InlineData("""{"formTypeId": null}""", "The FormTypeId field is required.")]
    [InlineData("""{"formTypeId": "6b0f5e8e-3c1a-4a52-9d55-1c2f1e7b9a10"}""", "Form type \"6b0f5e8e-3c1a-4a52-9d55-1c2f1e7b9a10\" does not exist.")]
    public async Task Create_missing_or_unknown_type_id_returns_400(string payload, string message) =>
        Assert.Equal(message, (string?)(await Errors(await PostJson(List, payload)))["formTypeId"]![0]);

    [Fact]
    public async Task Create_non_uuid_type_id_returns_400() =>
        await AssertUnreadableBody(await PostJson(List, """{"formTypeId": "nope"}"""));

    [Fact]
    public async Task Retrieve_and_delete()
    {
        var (_, q) = await SeedPair();
        Assert.Equal(q.Id.ToString(), (string?)(await Body(await Client.GetAsync(Detail(q.Id))))["id"]);
        Assert.Equal(204, (int)(await Client.DeleteAsync(Detail(q.Id))).StatusCode);
        Assert.Equal(404, (int)(await Client.GetAsync(Detail(q.Id))).StatusCode);
        Assert.Equal(404, (int)(await Client.DeleteAsync(Detail(q.Id))).StatusCode);
    }

    [Fact]
    public async Task Patch_name_keeps_answers()
    {
        var (_, q) = await SeedPair();
        var body = await Body(await Patch(Detail(q.Id), new { name = "Renamed" }));
        Assert.Equal("Renamed", (string?)body["name"]);
        Assert.True(JsonEquals(body["answers"], """{"q1": "Answer text"}"""));
    }

    [Fact]
    public async Task Patch_unknown_type_returns_400()
    {
        var (_, q) = await SeedPair();
        var unknown = Guid.NewGuid();
        var r = await Patch(Detail(q.Id), new { formTypeId = unknown });
        Assert.Equal($"Form type \"{unknown}\" does not exist.", (string?)(await Errors(r))["formTypeId"]![0]);
    }

    [Fact]
    public async Task By_token_returns_instance()
    {
        var (_, q) = await SeedPair();
        var body = await Body(await Client.GetAsync(ByToken(q.ShareToken)));
        Assert.Equal(q.Id.ToString(), (string?)body["id"]);
        Assert.NotNull(body["formType"]);
    }

    [Theory]
    [InlineData("/api/forms/by-token/6b0f5e8e-3c1a-4a52-9d55-1c2f1e7b9a10")]
    [InlineData("/api/forms/by-token/not-a-token")]
    public async Task By_token_unknown_returns_404(string url) =>
        Assert.Equal(404, (int)(await Client.GetAsync(url)).StatusCode);

    [Fact]
    public async Task Submit_sets_answers_snapshot_metrics_and_submitted_at()
    {
        var (type, q) = await SeedPair();
        var r = await Patch(Submit(q.ShareToken), new { answers = new { q1 = "hello" }, metrics = new { total_score = 42 } });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var body = await Body(r);
        Assert.True(JsonEquals(body["answers"], """{"q1": "hello"}"""));
        Assert.True(JsonEquals(body["metrics"], """{"total_score": 42}"""));
        Assert.True(JsonEquals(body["surveyJsonSnapshot"], type.FormJson));
        Assert.NotNull((string?)body["submittedAt"]);

        await using var db = Db();
        var saved = await db.Forms.SingleAsync();
        Assert.True(JsonEquals(saved.AnswersJson, """{"q1": "hello"}"""));
        Assert.True(JsonEquals(saved.FormJsonSnapshot, type.FormJson));
        Assert.NotNull(saved.SubmittedAt);
        Assert.Equal(saved.SubmittedAt, saved.UpdatedAt);
    }

    [Fact]
    public async Task Submit_without_metrics_defaults_to_empty_object()
    {
        var (_, q) = await SeedPair();
        var body = await Body(await Patch(Submit(q.ShareToken), new { answers = new { q1 = "hello" } }));
        Assert.True(JsonEquals(body["metrics"], "{}"));
    }

    [Fact]
    public async Task Submit_twice_returns_409_and_keeps_first_answers()
    {
        var (_, q) = await SeedPair();
        await Patch(Submit(q.ShareToken), new { answers = new { q1 = "first" } });
        var second = await Patch(Submit(q.ShareToken), new { answers = new { q1 = "second" } });
        await AssertProblem(second, 409, "This form was already submitted.");
        await using var db = Db();
        Assert.True(JsonEquals((await db.Forms.SingleAsync()).AnswersJson, """{"q1": "first"}"""));
    }

    [Fact]
    public async Task Concurrent_submits_give_one_200_and_one_409()
    {
        var (_, q) = await SeedPair();
        using var other = Fx.Factory.CreateClient();
        var results = await Task.WhenAll(
            Client.PatchAsJsonAsync(Submit(q.ShareToken), new { answers = new { q1 = "a" } }),
            other.PatchAsJsonAsync(Submit(q.ShareToken), new { answers = new { q1 = "b" } }));
        Assert.Equal([200, 409], results.Select(r => (int)r.StatusCode).Order());
    }

    [Fact]
    public async Task Submit_unknown_token_returns_404() =>
        Assert.Equal(404, (int)(await Patch(Submit(Guid.NewGuid()), new { answers = new { } })).StatusCode);

    [Fact]
    public async Task Prior_answers_empty_when_none_submitted()
    {
        var (_, q) = await SeedPair();
        Assert.True(JsonEquals(await Body(await Client.GetAsync(Prior(q.ShareToken))), """{"answers": {}}"""));
    }

    [Fact]
    public async Task Prior_answers_returns_latest_submitted_of_same_type_excluding_self()
    {
        var type = await Seed(NewType());
        var otherType = await Seed(NewType("Other"));
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await Seed(new Form { FormTypeId = type.Id, AnswersJson = """{"v": "old"}""", SubmittedAt = t0 });
        await Seed(new Form { FormTypeId = type.Id, AnswersJson = """{"v": "new"}""", SubmittedAt = t0.AddDays(1) });
        await Seed(new Form { FormTypeId = otherType.Id, AnswersJson = """{"v": "other"}""", SubmittedAt = t0.AddDays(2) });
        await Seed(new Form { FormTypeId = type.Id, AnswersJson = """{"v": "unsubmitted"}""" });
        var current = await Seed(new Form { FormTypeId = type.Id, AnswersJson = """{"v": "self"}""", SubmittedAt = t0.AddDays(3) });

        var body = await Body(await Client.GetAsync(Prior(current.ShareToken)));
        Assert.True(JsonEquals(body, """{"answers": {"v": "new"}}"""));
    }

    [Fact]
    public async Task Submitted_at_serializes_as_iso_8601_utc()
    {
        var type = await Seed(NewType());
        await Seed(new Form
        {
            FormTypeId = type.Id,
            SubmittedAt = new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc).AddTicks(1230),
        });
        var body = (await Body(await Client.GetAsync(List))).AsArray();
        Assert.Equal("2026-03-04T05:06:07.000123Z", (string?)body[0]!["submittedAt"]);
    }

    [Fact]
    public async Task Unicode_answers_round_trip()
    {
        var (_, q) = await SeedPair();
        const string text = "caf\u00e9 \u65e5\u672c <b>&amp;</b>";
        await Patch(Submit(q.ShareToken), new { answers = new { q1 = text } });
        var body = await Body(await Client.GetAsync(ByToken(q.ShareToken)));
        Assert.Equal(text, (string?)body["answers"]!["q1"]);
    }
}
