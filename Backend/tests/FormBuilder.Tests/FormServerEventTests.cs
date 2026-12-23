using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Data;

namespace FormBuilder.Tests;

// The rows the server writes for a form besides the respondent log: CreateForm and SubmitForm
// (issue #31 replaced the created and submitted events of form_events with them).
public class FormServerEventTests(PostgresFixture fx) : ApiTest(fx)
{
    private async Task<List<CommandLogEntry>> ServerRows(Guid formId)
    {
        await using var db = Db();
        return await db.CommandLog.Where(x => x.EntityId == formId && x.Seq == null).OrderBy(x => x.At).ToListAsync();
    }

    private async Task<(Guid Id, Guid Token)> CreateForm()
    {
        var type = await Seed(NewType());
        var body = await Body(await Client.PostAsJsonAsync("/api/forms", new { formTypeId = type.Id }));
        return ((Guid)body["id"]!, (Guid)body["shareToken"]!);
    }

    private Task<HttpResponseMessage> Submit(Guid token) =>
        Anonymous.PatchAsJsonAsync($"{Public}/forms/by-token/{token}/submit", new { answers = new { q1 = 1 } });

    [Fact]
    public async Task A_submit_without_a_browser_log_records_one_row()
    {
        var (id, token) = await CreateForm();

        Assert.Equal(200, (int)(await Submit(token)).StatusCode);
        Assert.Equal(409, (int)(await Submit(token)).StatusCode);

        var rows = await ServerRows(id);
        Assert.Equal(["CreateForm", "SubmitForm"], rows.Select(e => e.Command));
        await using var db = Db();
        var form = await db.Forms.SingleAsync(x => x.Id == id);
        Assert.Equal(form.SubmittedAt, rows[1].At);
        // No browser log, so there is nothing to compare.
        Assert.Null(form.EventsMatch);
    }

    [Fact]
    public async Task Concurrent_submits_record_one_row()
    {
        var (id, token) = await CreateForm();

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Submit(token)));

        Assert.Single(results, r => (int)r.StatusCode == 200);
        Assert.Single(await ServerRows(id), e => e.Command == "SubmitForm");
    }

    // The respondent resumes and the owner replays from seq 0; a server row would break both.
    [Fact]
    public async Task The_log_the_activity_and_started_at_hold_only_respondent_commands()
    {
        var (id, token) = await CreateForm();
        Assert.Equal("[]", (await Body(await Client.GetAsync("/api/forms/activity"))).ToJsonString());
        await using (var db = Db()) Assert.Null((await db.Forms.SingleAsync()).StartedAt);

        var events = new[] { new { seq = 0, command = "StartForm", at = "2026-01-01T00:00:00Z", payload = new { data = new { q1 = 1 }, pageNo = 0 } } };
        Assert.Equal(204, (int)(await Anonymous.PostAsJsonAsync($"{Public}/forms/by-token/{token}/commands", new { commands = events })).StatusCode);
        await Submit(token);

        foreach (var url in new[] { $"{Public}/forms/by-token/{token}/commands", $"/api/forms/{id}/commands" })
            Assert.Equal("StartForm", (string?)(await Body(await Client.GetAsync(url))).AsArray().Single()!["command"]);
        Assert.Equal(1, (int)(await Body(await Client.GetAsync("/api/forms/activity")))[0]!["commandCount"]!);
        await using var after = Db();
        var form = await after.Forms.SingleAsync();
        Assert.Equal((true, 0), (form.EventsMatch, form.EventGaps));
    }

    [Theory]
    [InlineData("created")]
    [InlineData("submitted")]
    public async Task A_respondent_cannot_send_a_server_event(string type)
    {
        var (id, token) = await CreateForm();

        var events = new[] { new { seq = 0, type, at = "2026-01-01T00:00:00Z", payload = new { } } };
        Assert.Equal(400, (int)(await Anonymous.PostAsJsonAsync($"{Public}/forms/by-token/{token}/commands", new { commands = events })).StatusCode);

        Assert.Single(await ServerRows(id));
    }
}
