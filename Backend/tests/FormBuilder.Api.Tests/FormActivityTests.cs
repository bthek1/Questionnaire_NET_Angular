using FormBuilder.Api.Api;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

public class FormActivityTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string Url = "/api/forms/activity";
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private async Task<Form> SeedForm(string name, FormType? type = null)
    {
        type ??= await Seed(NewType("Mood Check"));
        return await Seed(new Form { FormTypeId = type.Id, Name = name });
    }

    private async Task SeedEvents(Guid formId, int count, int startMinute = 0)
    {
        await using var db = Db();
        for (var seq = 0; seq < count; seq++)
        {
            db.FormEvents.Add(new FormEvent
            {
                FormId = formId,
                Seq = seq,
                Type = "value_changed",
                PayloadJson = $$"""{"name": "q1", "value": {{seq}}}""",
                ClientAt = T0.AddMinutes(startMinute + seq),
                ServerAt = T0.AddMinutes(startMinute + seq),
            });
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
            ["formId", "name", "formTypeId", "formTypeTitle", "startedAt", "submittedAt", "lastAt", "eventCount", "events"],
            body[0]!.AsObject().Select(p => p.Key));
        var ada = body[1]!;
        Assert.Equal(older.Id, (Guid)ada["formId"]!);
        Assert.Equal("Mood Check", (string?)ada["formTypeTitle"]);
        Assert.Equal("2026-01-01T00:01:00Z", (string?)ada["lastAt"]);
        Assert.Equal(2, (int)ada["eventCount"]!);
        Assert.Equal([1, 0], ada["events"]!.AsArray().Select(e => (int)e!["seq"]!));
        Assert.True(JsonEquals(ada["events"]![0]!["payload"], """{"name": "q1", "value": 1}"""));
    }

    [Fact]
    public async Task Each_form_carries_at_most_its_newest_events()
    {
        var form = await SeedForm("Ada");
        await SeedEvents(form.Id, FormActivityEndpoints.EventsPerForm + 5);

        var group = (await Body(await Client.GetAsync(Url))).AsArray().Single()!;

        Assert.Equal(FormActivityEndpoints.EventsPerForm + 5, (int)group["eventCount"]!);
        var seqs = group["events"]!.AsArray().Select(e => (int)e!["seq"]!).ToList();
        Assert.Equal(Enumerable.Range(5, FormActivityEndpoints.EventsPerForm).Reverse(), seqs);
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
