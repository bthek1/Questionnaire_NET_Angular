using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Data;

namespace FormBuilder.Tests;

public class FormEventTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string Changed = "Someone else changed this form. Load the new commands and send yours again.";

    private static string Events(Guid t) => $"{Public}/forms/by-token/{t}/commands";

    private async Task<Form> SeedForm(DateTime? submittedAt = null)
    {
        var type = await Seed(NewType());
        return await Seed(new Form { FormTypeId = type.Id, SubmittedAt = submittedAt });
    }

    private static object Event(int seq, string command = "ChangeAnswer", object? payload = null, string at = "2026-01-01T00:00:00Z") =>
        new { seq, command, at, payload = payload ?? new { name = "q1", value = seq } };

    private Task<HttpResponseMessage> Append(Guid token, params object[] events) =>
        Client.PostAsJsonAsync(Events(token), new { commands = events });

    private async Task<int> Stored(Guid formId)
    {
        await using var db = Db();
        return await db.RespondentLog.CountAsync(x => x.EntityId == formId);
    }

    [Fact]
    public async Task Append_then_list_returns_events_in_seq_order_with_exact_fields()
    {
        var form = await SeedForm();
        var r = await Append(form.ShareToken,
            Event(1, payload: new { name = "q1", value = "a", title = "Question 1" }),
            Event(0, "StartForm", new { data = new { }, pageNo = 0, formHash = "abc" }));
        Assert.Equal(204, (int)r.StatusCode);

        var body = (await Body(await Client.GetAsync(Events(form.ShareToken)))).AsArray();
        Assert.Equal([0, 1], body.Select(e => (int)e!["seq"]!));
        Assert.Equal(["seq", "command", "at", "payload", "visitor", "mine"], body[0]!.AsObject().Select(p => p.Key));
        Assert.Equal("StartForm", (string?)body[0]!["command"]);
        Assert.True(JsonEquals(body[1]!["payload"], """{"name": "q1", "value": "a", "title": "Question 1"}"""));
        Assert.Equal("2026-01-01T00:00:00Z", (string?)body[1]!["at"]);
    }

    [Fact]
    public async Task List_is_empty_for_a_form_without_events()
    {
        var form = await SeedForm();
        Assert.Equal("[]", (await Body(await Client.GetAsync(Events(form.ShareToken)))).ToJsonString());
    }

    [Fact]
    public async Task A_retried_batch_stores_nothing_twice()
    {
        var form = await SeedForm();
        await Append(form.ShareToken, Event(0), Event(1));
        var retry = await Append(form.ShareToken, Event(0), Event(1), Event(2));
        Assert.Equal(204, (int)retry.StatusCode);
        Assert.Equal(3, await Stored(form.Id));
    }

    [Fact]
    public async Task A_seq_that_holds_another_event_returns_409_and_stores_nothing_of_the_batch()
    {
        var form = await SeedForm();
        await Append(form.ShareToken, Event(0, payload: new { name = "q1", value = "first" }));
        foreach (var other in new[]
        {
            Event(0, payload: new { name = "q1", value = "second" }),
            Event(0, "ChangePage", new { name = "q1", value = "first" }),
            Event(0, payload: new { name = "q1", value = "first" }, at: "2026-01-01T00:00:01Z"),
        })
            await AssertProblem(await Append(form.ShareToken, other, Event(1)), 409, Changed);

        var body = (await Body(await Client.GetAsync(Events(form.ShareToken)))).AsArray();
        Assert.Equal("first", (string?)Assert.Single(body)!["payload"]!["value"]);
    }

    [Fact]
    public async Task Of_many_writers_at_once_one_gets_each_seq_and_the_others_get_409()
    {
        var form = await SeedForm();

        var codes = (await Task.WhenAll(Enumerable.Range(0, 8).Select(i =>
            Append(form.ShareToken, Event(0, payload: new { name = "q1", value = $"writer {i}" })))))
            .Select(r => (int)r.StatusCode).ToList();

        Assert.Equal(1, codes.Count(c => c == 204));
        Assert.Equal(7, codes.Count(c => c == 409));
        Assert.Equal(1, await Stored(form.Id));
    }

    [Fact]
    public async Task After_returns_only_later_events()
    {
        var form = await SeedForm();
        await Append(form.ShareToken, Event(0), Event(1), Event(2));

        var body = (await Body(await Client.GetAsync(Events(form.ShareToken) + "?after=0"))).AsArray();

        Assert.Equal([1, 2], body.Select(e => (int)e!["seq"]!));
        Assert.Empty((await Body(await Client.GetAsync(Events(form.ShareToken) + "?after=2"))).AsArray());
    }

    [Fact]
    public async Task An_empty_batch_is_accepted()
    {
        var form = await SeedForm();
        Assert.Equal(204, (int)(await Append(form.ShareToken)).StatusCode);
    }

    [Fact]
    public async Task Client_time_with_an_offset_is_stored_as_utc()
    {
        var form = await SeedForm();
        await Append(form.ShareToken, Event(0, at: "2026-01-01T10:00:00+10:00"));
        var body = await Body(await Client.GetAsync(Events(form.ShareToken)));
        Assert.Equal("2026-01-01T00:00:00Z", (string?)body[0]!["at"]);
    }

    [Fact]
    public async Task Server_time_is_recorded_separately()
    {
        var form = await SeedForm();
        await Append(form.ShareToken, Event(0, at: "2020-01-01T00:00:00Z"));
        await using var db = Db();
        var stored = await db.RespondentLog.SingleAsync(x => x.EntityId == form.Id);
        Assert.Equal(new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc), stored.ClientAt);
        Assert.True(stored.At > stored.ClientAt);
    }

    private async Task<DateTime?> StartedAt(Guid formId)
    {
        await using var db = Db();
        return (await db.Forms.SingleAsync(x => x.Id == formId)).StartedAt;
    }

    [Fact]
    public async Task The_first_stored_event_sets_started_at_and_later_batches_keep_it()
    {
        var form = await SeedForm();
        Assert.Null(await StartedAt(form.Id));

        await Append(form.ShareToken, Event(0));
        var first = await StartedAt(form.Id);
        Assert.NotNull(first);

        await Append(form.ShareToken, Event(1));
        Assert.Equal(first, await StartedAt(form.Id));
        var body = await Body(await Client.GetAsync($"/api/forms/{form.Id}"));
        Assert.NotNull((string?)body["startedAt"]);
    }

    [Fact]
    public async Task An_empty_batch_does_not_start_the_form()
    {
        var form = await SeedForm();
        await Append(form.ShareToken);
        Assert.Null(await StartedAt(form.Id));
    }

    [Fact]
    public async Task A_rejected_batch_does_not_start_the_form()
    {
        var form = await SeedForm(submittedAt: DateTime.UtcNow);
        await Append(form.ShareToken, Event(0));
        Assert.Null(await StartedAt(form.Id));
    }

    [Fact]
    public async Task Unknown_token_returns_404()
    {
        var token = Guid.NewGuid();
        await AssertProblem(await Client.GetAsync(Events(token)), 404, "Form not found.");
        await AssertProblem(await Append(token, Event(0)), 404, "Form not found.");
    }

    [Fact]
    public async Task Append_after_submit_returns_409_and_stores_nothing()
    {
        var form = await SeedForm(submittedAt: DateTime.UtcNow);
        await AssertProblem(await Append(form.ShareToken, Event(0)), 409, "This form was already submitted.");
        Assert.Equal(0, await Stored(form.Id));
    }

    [Fact]
    public async Task Submitted_form_still_lists_its_events()
    {
        var form = await SeedForm();
        await Append(form.ShareToken, Event(0));
        await Client.PatchAsJsonAsync($"{Public}/forms/by-token/{form.ShareToken}/submit", new { answers = new { q1 = 0 } });
        Assert.Single((await Body(await Client.GetAsync(Events(form.ShareToken)))).AsArray());
    }

    [Fact]
    public async Task After_the_submit_only_the_owner_reads_the_log()
    {
        var form = await SeedForm();
        await Append(form.ShareToken, Event(0, "StartForm", new { data = new { q1 = "secret" } }),
            Event(1, payload: new { name = "q1", value = "secret" }), Event(2, "CompleteForm", new { }));
        var other = await SignedInClient("other@example.com");
        Assert.Equal(3, (await Body(await Anonymous.GetAsync(Events(form.ShareToken)))).AsArray().Count);

        await SubmitForm(form.ShareToken, new { q1 = "secret" });

        Assert.Equal(3, (await Body(await Client.GetAsync(Events(form.ShareToken)))).AsArray().Count);
        foreach (var client in new[] { Anonymous, other })
        {
            var log = await Body(await client.GetAsync(Events(form.ShareToken)));
            Assert.Equal("CompleteForm", (string?)Assert.Single(log.AsArray())!["command"]);
            Assert.DoesNotContain("secret", log.ToJsonString());
        }
    }

    [Theory]
    [InlineData("{}", "commands", "The Commands field is required.")]
    [InlineData("""{"commands": [{"command": "StartForm", "at": "2026-01-01T00:00:00Z", "payload": {}}]}""", "commands[0].seq", "The Seq field is required.")]
    [InlineData("""{"commands": [{"seq": -1, "command": "StartForm", "at": "2026-01-01T00:00:00Z", "payload": {}}]}""", "commands[0].seq", "The field Seq must be between 0 and 2147483647.")]
    [InlineData("""{"commands": [{"seq": 0, "command": "deleted", "at": "2026-01-01T00:00:00Z", "payload": {}}]}""", "commands[0].command", "The Command field must be StartForm, ChangeAnswer, ChangePage, JumpTo, CompleteForm, OpenForm or CloseForm.")]
    [InlineData("""{"commands": [{"seq": 0, "command": "StartForm", "payload": {}}]}""", "commands[0].at", "The At field is required.")]
    [InlineData("""{"commands": [{"seq": 0, "command": "StartForm", "at": "2026-01-01T00:00:00Z"}]}""", "commands[0].payload", "The Payload field is required.")]
    [InlineData("""{"commands": [{"seq": 0, "command": "StartForm", "at": "2026-01-01T00:00:00Z", "payload": [1]}]}""", "commands[0].payload", "The payload must be a JSON object.")]
    [InlineData("""{"commands": [{"seq": 0, "command": "StartForm", "at": "2026-01-01T00:00:00Z", "payload": {}}, {"seq": 0, "command": "CompleteForm", "at": "2026-01-01T00:00:00Z", "payload": {}}]}""", "commands", "Each seq may appear only once in a batch.")]
    public async Task Invalid_batches_return_400_with_the_field_error(string payload, string field, string message)
    {
        var form = await SeedForm();
        var errors = (await Errors(await PostJson(Events(form.ShareToken), payload))).AsObject();
        Assert.True(errors.ContainsKey(field), $"errors has {string.Join(", ", errors.Select(e => e.Key))}");
        Assert.Equal(message, (string?)errors[field]![0]);
        Assert.Equal(0, await Stored(form.Id));
    }

    [Fact]
    public async Task A_batch_over_500_events_returns_400()
    {
        var form = await SeedForm();
        var events = Enumerable.Range(0, 501).Select(i => Event(i)).ToArray();
        var errors = await Errors(await Append(form.ShareToken, events));
        Assert.Equal("A batch holds at most 500 commands.", (string?)errors["commands"]![0]);
    }

    [Fact]
    public async Task Stores_a_5_mb_file_and_refuses_a_payload_over_7_mb()
    {
        var form = await SeedForm();
        var file = "data:image/jpeg;base64," + Convert.ToBase64String(new byte[5 * 1024 * 1024]);
        var stored = await Append(form.ShareToken, Event(0, payload: new { name = "photo", value = new[] { new { name = "a.jpg", type = "image/jpeg", content = file } } }));
        Assert.Equal(204, (int)stored.StatusCode);

        var errors = await Errors(await Append(form.ShareToken, Event(1, payload: new { name = "q1", value = new string('x', 7 * 1024 * 1024) })));
        Assert.Equal("The payload may be at most 7 MB.", (string?)errors["commands[0].payload"]![0]);
        Assert.Equal(1, await Stored(form.Id));
    }

    [Fact]
    public async Task A_form_stores_at_most_50_mb_but_still_takes_small_answers_and_resends()
    {
        var form = await SeedForm();
        object Large(int seq) => Event(seq, payload: new { name = "photo", value = new string('x', 7 * 1024 * 1024 - 100) });
        for (var seq = 0; seq < 7; seq++) Assert.Equal(204, (int)(await Append(form.ShareToken, Large(seq))).StatusCode);

        await AssertProblem(await Append(form.ShareToken, Large(7)), 400, "A form stores at most 50 MB of changes.");
        Assert.Equal(204, (int)(await Append(form.ShareToken, Large(6))).StatusCode);
        Assert.Equal(204, (int)(await Append(form.ShareToken, Event(7))).StatusCode);
        Assert.Equal(8, await Stored(form.Id));
    }

    [Fact]
    public async Task A_form_stores_at_most_5000_events_but_accepts_resends()
    {
        var form = await SeedForm();
        var at = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await using (var db = Db())
        {
            db.CommandLog.AddRange(Enumerable.Range(0, 5000).Select(i =>
                RespondentRow(form.Id, i, "ChangePage", """{"pageNo": 0}""", at, at)));
            await db.SaveChangesAsync();
        }

        await AssertProblem(await Append(form.ShareToken, Event(5000)), 400, "A form stores at most 5000 commands.");
        Assert.Equal(204, (int)(await Append(form.ShareToken, Event(4999, "ChangePage", new { pageNo = 0 }))).StatusCode);
        Assert.Equal(5000, await Stored(form.Id));
    }

    [Fact]
    public async Task The_owner_lists_events_by_form_id()
    {
        var form = await SeedForm();
        var other = await SeedForm();
        await Append(form.ShareToken, Event(1), Event(0));
        await Append(other.ShareToken, Event(0));

        var body = (await Body(await Client.GetAsync($"/api/forms/{form.Id}/commands"))).AsArray();
        Assert.Equal([0, 1], body.Select(e => (int)e!["seq"]!));
        await AssertProblem(await Client.GetAsync($"/api/forms/{Guid.NewGuid()}/commands"), 404, "Form not found.");
    }

    private Task<HttpResponseMessage> SubmitForm(Guid token, object answers) =>
        Client.PatchAsJsonAsync($"{Public}/forms/by-token/{token}/submit", new { answers });

    private async Task<Form> Reload(Guid id)
    {
        await using var db = Db();
        return await db.Forms.SingleAsync(x => x.Id == id);
    }

    private static object Started(object? data = null) =>
        Event(0, "StartForm", new { data = data ?? new { }, pageNo = 0, formHash = "x" });

    [Fact]
    public async Task Submit_records_a_match_when_the_log_folds_to_the_answers()
    {
        var form = await SeedForm();
        await Append(form.ShareToken, Started(new { name = "Anon" }),
            Event(1, payload: new { name = "mood", value = 3 }),
            Event(2, payload: new { name = "tags", value = new[] { "a" } }),
            Event(3, "CompleteForm", new { }));
        Assert.Equal(200, (int)(await SubmitForm(form.ShareToken, new { tags = new[] { "a" }, mood = 3, name = "Anon" })).StatusCode);

        var saved = await Reload(form.Id);
        Assert.True(saved.EventsMatch);
        Assert.Equal(0, saved.EventGaps);
    }

    [Fact]
    public async Task Submit_still_succeeds_when_the_log_differs_and_records_the_mismatch()
    {
        var form = await SeedForm();
        await Append(form.ShareToken, Started(), Event(1, payload: new { name = "mood", value = 3 }));
        var r = await SubmitForm(form.ShareToken, new { mood = 4 });
        Assert.Equal(200, (int)r.StatusCode);
        Assert.Equal(4, (int?)(await Body(r))["answers"]!["mood"]);

        var saved = await Reload(form.Id);
        Assert.False(saved.EventsMatch);
        Assert.Equal(0, saved.EventGaps);
    }

    [Fact]
    public async Task Submit_counts_missing_seqs_as_gaps()
    {
        var form = await SeedForm();
        await Append(form.ShareToken, Started(), Event(3, payload: new { name = "mood", value = 3 }));
        await SubmitForm(form.ShareToken, new { mood = 3 });

        var saved = await Reload(form.Id);
        Assert.True(saved.EventsMatch);
        Assert.Equal(2, saved.EventGaps);
    }

    [Fact]
    public async Task Submit_without_a_log_leaves_the_check_empty()
    {
        var form = await SeedForm();
        await SubmitForm(form.ShareToken, new { mood = 3 });
        var saved = await Reload(form.Id);
        Assert.Null(saved.EventsMatch);
        Assert.Null(saved.EventGaps);
    }

    [Fact]
    public async Task Deleting_the_form_deletes_its_events()
    {
        var form = await SeedForm();
        await Append(form.ShareToken, Event(0), Event(1));
        Assert.Equal(204, (int)(await Client.DeleteAsync($"/api/forms/{form.Id}")).StatusCode);
        await using var db = Db();
        Assert.False(await db.RespondentLog.AnyAsync());
    }
}
