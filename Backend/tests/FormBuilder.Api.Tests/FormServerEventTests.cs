using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

// The created and submitted events that the server writes to form_events itself.
public class FormServerEventTests(PostgresFixture fx) : ApiTest(fx)
{
    private async Task<List<FormEvent>> ServerEvents(Guid formId)
    {
        await using var db = Db();
        return await db.FormEvents.Where(x => x.FormId == formId && x.Seq == null).OrderBy(x => x.Id).ToListAsync();
    }

    private async Task<(Guid Id, Guid Token)> CreateForm()
    {
        var type = await Seed(NewType());
        var body = await Body(await Client.PostAsJsonAsync("/api/forms", new { formTypeId = type.Id }));
        return ((Guid)body["id"]!, (Guid)body["shareToken"]!);
    }

    private Task<HttpResponseMessage> Submit(Guid token) =>
        Anonymous.PatchAsJsonAsync($"/api/forms/by-token/{token}/submit", new { answers = new { q1 = 1 } });

    [Fact]
    public async Task Every_way_to_create_a_form_records_one_created_event()
    {
        var type = await Seed(NewType());
        var batteryType = await Seed(new BatteryType { Title = "Battery", FormTypeIds = [type.Id, type.Id] });
        var open = (Guid)(await Body(await Client.PostAsJsonAsync("/api/forms", new { formTypeId = type.Id, isPublic = true })))["id"]!;
        await Anonymous.PostAsJsonAsync("/api/forms", new { formTypeId = type.Id });
        await Anonymous.PostAsync($"/api/forms/{open}/responses", null);
        await Client.PostAsJsonAsync("/api/batteries", new { batteryTypeId = batteryType.Id });

        await using var db = Db();
        var forms = await db.Forms.ToListAsync();
        Assert.Equal(5, forms.Count);
        var events = await db.FormEvents.ToListAsync();
        Assert.Equal(forms.Select(f => f.Id).Order(), events.Select(e => e.FormId).Order());
        Assert.All(events, e =>
        {
            Assert.Equal(("created", null, "{}"), (e.Type, e.Seq, e.PayloadJson));
            Assert.Equal(forms.Single(f => f.Id == e.FormId).CreatedAt, e.ServerAt);
        });
    }

    [Fact]
    public async Task A_submit_without_a_browser_log_records_one_submitted_event()
    {
        var (id, token) = await CreateForm();

        Assert.Equal(200, (int)(await Submit(token)).StatusCode);
        Assert.Equal(409, (int)(await Submit(token)).StatusCode);

        var events = await ServerEvents(id);
        Assert.Equal(["created", "submitted"], events.Select(e => e.Type));
        await using var db = Db();
        var form = await db.Forms.SingleAsync(x => x.Id == id);
        Assert.Equal((form.SubmittedAt, form.SubmittedAt), (events[1].ServerAt, events[1].ClientAt));
        // No browser log, so there is nothing to compare.
        Assert.Null(form.EventsMatch);
    }

    [Fact]
    public async Task Concurrent_submits_record_one_submitted_event()
    {
        var (id, token) = await CreateForm();

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Submit(token)));

        Assert.Single(results, r => (int)r.StatusCode == 200);
        Assert.Single(await ServerEvents(id), e => e.Type == "submitted");
    }

    [Fact]
    public async Task Renaming_a_form_records_nothing()
    {
        var (id, _) = await CreateForm();
        await Patch($"/api/forms/{id}", new { name = "Renamed" });
        Assert.Single(await ServerEvents(id));
    }

    // The respondent resumes and the owner replays from seq 0; a server event would break both.
    [Fact]
    public async Task The_log_the_activity_and_started_at_hold_only_respondent_events()
    {
        var (id, token) = await CreateForm();
        Assert.Equal("[]", (await Body(await Client.GetAsync("/api/forms/activity"))).ToJsonString());
        await using (var db = Db()) Assert.Null((await db.Forms.SingleAsync()).StartedAt);

        var events = new[] { new { seq = 0, type = "started", at = "2026-01-01T00:00:00Z", payload = new { data = new { q1 = 1 }, pageNo = 0 } } };
        Assert.Equal(204, (int)(await Anonymous.PostAsJsonAsync($"/api/forms/by-token/{token}/events", new { events })).StatusCode);
        await Submit(token);

        foreach (var url in new[] { $"/api/forms/by-token/{token}/events", $"/api/forms/{id}/events" })
            Assert.Equal("started", (string?)(await Body(await Client.GetAsync(url))).AsArray().Single()!["type"]);
        Assert.Equal(1, (int)(await Body(await Client.GetAsync("/api/forms/activity")))[0]!["eventCount"]!);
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
        Assert.Equal(400, (int)(await Anonymous.PostAsJsonAsync($"/api/forms/by-token/{token}/events", new { events })).StatusCode);

        Assert.Single(await ServerEvents(id));
    }

    [Fact]
    public async Task The_migration_backfills_existing_forms_and_can_be_undone()
    {
        const string before = "20261212020404_AddPublicForms";
        await using var db = Fx.NewDb(await Fx.CreateDatabaseAsync("server_events"));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(before);
        // Raw SQL: the model already has the later columns.
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO form_types (id, title, form_json, created_at, updated_at)
            VALUES ('00000000-0000-0000-0000-000000000001', 'T', '{{}}', now(), now());
            INSERT INTO forms (id, form_type_id, name, share_token, answers_json, form_json_snapshot, metrics_json,
                               is_public, is_public_response, created_at, updated_at, submitted_at)
            SELECT gen_random_uuid(), '00000000-0000-0000-0000-000000000001', name, gen_random_uuid(), '{{}}', '{{}}', '{{}}',
                   false, false, '2026-01-01T00:00:00Z', now(), submitted_at
            FROM (VALUES ('open', NULL::timestamptz), ('done', '2026-01-02T00:00:00Z')) AS v(name, submitted_at);
            INSERT INTO form_events (form_id, seq, type, payload_json, client_at, server_at)
            SELECT id, 0, 'started', '{{}}', now(), now() FROM forms;
            """);

        await migrator.MigrateAsync();
        var rows = await db.FormEvents.Where(e => e.Seq == null)
            .Join(db.Forms, e => e.FormId, f => f.Id, (e, f) => new { f.Name, e.Type, e.ServerAt })
            .OrderBy(x => x.ServerAt).ThenBy(x => x.Name).ToListAsync();
        Assert.Equal([("done", "created", 1), ("open", "created", 1), ("done", "submitted", 2)],
            rows.Select(x => (x.Name, x.Type, x.ServerAt.Day)));

        await migrator.MigrateAsync(before);
        Assert.Equal([2], await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM form_events").ToListAsync());
    }
}
