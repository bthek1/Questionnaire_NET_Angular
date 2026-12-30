using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;

namespace FormBuilder.Tests;

public class FormActivityTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string Url = "/api/forms/activity";
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private async Task<Form> SeedForm(string name, FormType? type = null)
    {
        type ??= await Seed(NewType("Mood Check"));
        return await Seed(new Form { FormTypeId = type.Id, Name = name });
    }

    private async Task SeedEvents(Guid formId, int count, int startMinute = 0, int clientSkewMinutes = 0)
    {
        await using var db = Db();
        for (var seq = 0; seq < count; seq++)
        {
            db.CommandLog.Add(RespondentRow(formId, seq, "ChangeAnswer", $$"""{"name": "q1", "value": {{seq}}}""",
                T0.AddMinutes(startMinute + seq + clientSkewMinutes), T0.AddMinutes(startMinute + seq)));
        }
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Groups_events_by_form_newest_activity_first_with_exact_fields()
    {
        var older = await SeedForm("Ada");
        var newer = await SeedForm("Bo");
        await SeedEvents(older.Id, 2, startMinute: 0);
        await SeedEvents(newer.Id, 1, startMinute: 10);

        var body = (await Body(await Client.GetAsync(Url))).AsArray();

        Assert.Equal(["Bo", "Ada"], body.Select(g => (string?)g!["name"]));
        Assert.Equal(
            ["formId", "name", "formTypeId", "formTypeTitle", "startedAt", "submittedAt", "lastAt", "commandCount", "commands"],
            body[0]!.AsObject().Select(p => p.Key));
        var ada = body[1]!;
        Assert.Equal(older.Id, (Guid)ada["formId"]!);
        Assert.Equal("Mood Check", (string?)ada["formTypeTitle"]);
        Assert.Equal("2026-01-01T00:01:00Z", (string?)ada["lastAt"]);
        Assert.Equal(2, (int)ada["commandCount"]!);
        Assert.Equal([1, 0], ada["commands"]!.AsArray().Select(e => (int)e!["seq"]!));
        Assert.True(JsonEquals(ada["commands"]![0]!["payload"], """{"name": "q1", "value": 1}"""));
    }

    [Fact]
    public async Task Leaves_the_content_of_large_answers_out()
    {
        var form = await SeedForm("Ada");
        // Random, because the size that counts is the compressed one.
        var noise = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(50_000));
        await using (var db = Db())
        {
            db.CommandLog.AddRange(
                RespondentRow(form.Id, 0, "StartForm", $$"""{"data": {"x": "{{noise}}"}, "pageNo": 0, "formHash": "h"}""", T0, T0),
                RespondentRow(form.Id, 1, "ChangeAnswer", $$"""{"name": "photo", "title": "Photo", "value": [{"name": "a.jpg", "type": "image/jpeg", "content": "{{noise}}"}]}""", T0, T0),
                RespondentRow(form.Id, 2, "ChangeAnswer", $$"""{"name": "essay", "value": "{{noise}}"}""", T0, T0));
            await db.SaveChangesAsync();
        }

        var body = (await Body(await Client.GetAsync(Url))).AsArray();

        var payloads = body[0]!["commands"]!.AsArray().Select(c => c!["payload"]).ToList();
        Assert.True(JsonEquals(payloads[0], """{"name": "essay", "value": "(large answer)"}"""));
        Assert.True(JsonEquals(payloads[1], """{"name": "photo", "title": "Photo", "value": ["a.jpg"]}"""));
        Assert.Null(payloads[2]!["data"]);
    }

    [Fact]
    public async Task Orders_by_server_time_even_when_a_client_clock_is_wrong()
    {
        // The newer batch comes from a browser whose clock is a day behind.
        var older = await SeedForm("Ada");
        var newer = await SeedForm("Bo");
        await SeedEvents(older.Id, 1, startMinute: 0);
        await SeedEvents(newer.Id, 1, startMinute: 10, clientSkewMinutes: -24 * 60);

        var body = (await Body(await Client.GetAsync(Url))).AsArray();

        Assert.Equal(["Bo", "Ada"], body.Select(g => (string?)g!["name"]));
        Assert.Equal("2026-01-01T00:10:00Z", (string?)body[0]!["lastAt"]);
        Assert.Equal("2025-12-31T00:10:00Z", (string?)body[0]!["commands"]![0]!["at"]);
    }

    [Fact]
    public async Task Carries_the_status_dates_of_the_form()
    {
        var type = await Seed(NewType());
        var form = await Seed(new Form
        {
            FormTypeId = type.Id,
            Name = "Done",
            StartedAt = T0,
            SubmittedAt = T0.AddHours(1),
        });
        await SeedEvents(form.Id, 1);

        var group = (await Body(await Client.GetAsync(Url))).AsArray().Single()!;

        Assert.Equal("2026-01-01T00:00:00Z", (string?)group["startedAt"]);
        Assert.Equal("2026-01-01T01:00:00Z", (string?)group["submittedAt"]);
    }

    [Fact]
    public async Task Each_form_carries_at_most_its_newest_events()
    {
        var form = await SeedForm("Ada");
        await SeedEvents(form.Id, FormActivityController.CommandsPerForm + 5);

        var group = (await Body(await Client.GetAsync(Url))).AsArray().Single()!;

        Assert.Equal(FormActivityController.CommandsPerForm + 5, (int)group["commandCount"]!);
        var seqs = group["commands"]!.AsArray().Select(e => (int)e!["seq"]!).ToList();
        Assert.Equal(Enumerable.Range(5, FormActivityController.CommandsPerForm).Reverse(), seqs);
    }

    [Fact]
    public async Task Forms_without_events_are_left_out_and_limit_caps_the_groups()
    {
        var type = await Seed(NewType());
        await SeedForm("Quiet", type);
        for (var i = 0; i < 3; i++) await SeedEvents((await SeedForm($"F{i}", type)).Id, 1, startMinute: i);

        var body = (await Body(await Client.GetAsync($"{Url}?limit=2"))).AsArray();

        Assert.Equal(["F2", "F1"], body.Select(g => (string?)g!["name"]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task Rejects_a_limit_outside_1_to_100(int limit)
    {
        var r = await Client.GetAsync($"{Url}?limit={limit}");
        Assert.Equal(400, (int)r.StatusCode);
        Assert.Equal(["The field limit must be between 1 and 100."],
            (await Errors(r))["limit"]!.AsArray().Select(m => (string?)m));
    }

    [Fact]
    public async Task Shows_only_the_signed_in_owners_forms()
    {
        await SeedEvents((await SeedForm("Owner form")).Id, 1);
        var other = await SignedInClient("other@example.com");

        Assert.Equal("[]", (await Body(await other.GetAsync(Url))).ToJsonString());
        Assert.Equal(401, (int)(await Anonymous.GetAsync(Url)).StatusCode);
    }
}
