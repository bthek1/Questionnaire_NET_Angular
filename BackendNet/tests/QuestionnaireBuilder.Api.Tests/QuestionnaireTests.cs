using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using QuestionnaireBuilder.Api.Data;

namespace QuestionnaireBuilder.Api.Tests;

public class QuestionnaireTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string List = "/api/questionnaires/";
    private static string Detail(Guid id) => $"/api/questionnaires/{id}/";
    private static string ByToken(Guid t) => $"/api/questionnaires/by-token/{t}/";
    private static string Submit(Guid t) => $"/api/questionnaires/by-token/{t}/submit/";
    private static string Prior(Guid t) => $"/api/questionnaires/by-token/{t}/prior-answers/";

    private async Task<(QuestionnaireType Type, Questionnaire Q)> SeedPair(string answers = """{"q1": "Answer text"}""")
    {
        var type = await Seed(NewType());
        var q = await Seed(new Questionnaire { QuestionnaireTypeId = type.Id, AnswersJson = answers });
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
        Assert.Equal(type.Title, (string?)body[0]!["questionnaireType"]!["title"]);
    }

    [Fact]
    public async Task Create_returns_exact_fields_and_defaults()
    {
        var type = await Seed(NewType());
        var r = await Client.PostAsJsonAsync(List, new { questionnaireTypeId = type.Id });
        Assert.Equal(201, (int)r.StatusCode);
        var body = (await Body(r)).AsObject();
        Assert.Equal(
            ["id", "questionnaireTypeId", "questionnaireType", "name", "shareToken", "answers", "metrics",
             "submittedAt", "surveyJsonSnapshot", "createdAt", "updatedAt"],
            body.Select(p => p.Key));
        Assert.Null(body["submittedAt"]);
        Assert.Equal("", (string?)body["name"]);
        Assert.True(JsonEquals(body["answers"], "{}"));
        Assert.True(JsonEquals(body["metrics"], "{}"));
        Assert.True(JsonEquals(body["surveyJsonSnapshot"], "{}"));
        Assert.True(Guid.TryParse((string?)body["shareToken"], out _));
        await using var db = Db();
        Assert.Equal(1, await db.Questionnaires.CountAsync(x => x.QuestionnaireTypeId == type.Id));
    }

    [Fact]
    public async Task Create_accepts_name_answers_metrics_and_ignores_read_only()
    {
        var type = await Seed(NewType());
        var token = Guid.NewGuid();
        var body = await Body(await Client.PostAsJsonAsync(List, new
        {
            questionnaireTypeId = type.Id, name = "Run", answers = new { q1 = "a" }, metrics = new { total = 3 },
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
    [InlineData("{}", "This field is required.")]
    [InlineData("""{"questionnaireTypeId": null}""", "This field may not be null.")]
    [InlineData("""{"questionnaireTypeId": "nope"}""", "Must be a valid UUID.")]
    [InlineData("""{"questionnaireTypeId": "6b0f5e8e-3c1a-4a52-9d55-1c2f1e7b9a10"}""", "Invalid pk \"6b0f5e8e-3c1a-4a52-9d55-1c2f1e7b9a10\" - object does not exist.")]
    public async Task Create_invalid_type_id_returns_400(string payload, string message)
    {
        var r = await Client.PostAsync(List, new StringContent(payload, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(400, (int)r.StatusCode);
        Assert.Equal(message, (string?)(await Body(r))["questionnaireTypeId"]![0]);
    }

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
        Assert.Equal(400, (int)(await Patch(Detail(q.Id), new { questionnaireTypeId = Guid.NewGuid() })).StatusCode);
    }

    [Fact]
    public async Task By_token_returns_instance()
    {
        var (_, q) = await SeedPair();
        var body = await Body(await Client.GetAsync(ByToken(q.ShareToken)));
        Assert.Equal(q.Id.ToString(), (string?)body["id"]);
        Assert.NotNull(body["questionnaireType"]);
    }

    [Theory]
    [InlineData("/api/questionnaires/by-token/6b0f5e8e-3c1a-4a52-9d55-1c2f1e7b9a10/")]
    [InlineData("/api/questionnaires/by-token/not-a-token/")]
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
        Assert.True(JsonEquals(body["surveyJsonSnapshot"], type.QuestionnaireJson));
        Assert.NotNull((string?)body["submittedAt"]);

        await using var db = Db();
        var saved = await db.Questionnaires.SingleAsync();
        Assert.True(JsonEquals(saved.AnswersJson, """{"q1": "hello"}"""));
        Assert.True(JsonEquals(saved.QuestionnaireJsonSnapshot, type.QuestionnaireJson));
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
        Assert.Equal(409, (int)second.StatusCode);
        Assert.Equal("Already submitted.", (string?)(await Body(second))["detail"]);
        await using var db = Db();
        Assert.True(JsonEquals((await db.Questionnaires.SingleAsync()).AnswersJson, """{"q1": "first"}"""));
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
        await Seed(new Questionnaire { QuestionnaireTypeId = type.Id, AnswersJson = """{"v": "old"}""", SubmittedAt = t0 });
        await Seed(new Questionnaire { QuestionnaireTypeId = type.Id, AnswersJson = """{"v": "new"}""", SubmittedAt = t0.AddDays(1) });
        await Seed(new Questionnaire { QuestionnaireTypeId = otherType.Id, AnswersJson = """{"v": "other"}""", SubmittedAt = t0.AddDays(2) });
        await Seed(new Questionnaire { QuestionnaireTypeId = type.Id, AnswersJson = """{"v": "unsubmitted"}""" });
        var current = await Seed(new Questionnaire { QuestionnaireTypeId = type.Id, AnswersJson = """{"v": "self"}""", SubmittedAt = t0.AddDays(3) });

        var body = await Body(await Client.GetAsync(Prior(current.ShareToken)));
        Assert.True(JsonEquals(body, """{"answers": {"v": "new"}}"""));
    }

    [Fact]
    public async Task Submitted_at_serializes_like_drf()
    {
        var type = await Seed(NewType());
        await Seed(new Questionnaire
        {
            QuestionnaireTypeId = type.Id,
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
        var raw = await (await Client.GetAsync(ByToken(q.ShareToken))).Content.ReadAsStringAsync();
        Assert.Contains(text, raw);
    }
}
