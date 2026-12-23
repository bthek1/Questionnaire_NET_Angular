using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using FormBuilder.FormApi.Data;

namespace FormBuilder.Tests;

// Issue #31: respondent commands, submits and visitor writes are rows of command_log.
public class RespondentCommandTests(PostgresFixture fx) : ApiTest(fx)
{
    private static string Events(Guid t) => $"{Public}/forms/by-token/{t}/commands";

    private static object Event(int seq, string command = "ChangeAnswer", object? payload = null) =>
        new { seq, command, at = "2026-01-01T00:00:00Z", payload = payload ?? new { name = "q1", value = seq } };

    private async Task<Form> SeedForm(string name = "Ada")
    {
        var type = await Seed(NewType());
        return await Seed(new Form { FormTypeId = type.Id, Name = name });
    }

    private async Task<List<CommandLogEntry>> Respondent(Guid formId)
    {
        await using var db = Db();
        return await db.CommandLog.Where(x => x.EntityId == formId && x.Seq != null).OrderBy(x => x.Seq).ToListAsync();
    }

    [Fact]
    public async Task A_batch_is_one_row_per_event()
    {
        var form = await SeedForm();
        var r = await Anonymous.PostAsJsonAsync(Events(form.ShareToken), new
        {
            commands = new[]
            {
                Event(0, "StartForm", new { data = new { }, pageNo = 0, formHash = "abc" }),
                Event(1, payload: new { name = "q1", value = "secret answer" }),
                Event(2, "ChangePage", new { pageNo = 1 }),
            },
        });
        Assert.Equal(204, (int)r.StatusCode);

        var rows = await Respondent(form.Id);
        Assert.Equal(["StartForm", "ChangeAnswer", "ChangePage"], rows.Select(x => x.Command));
        Assert.Equal([0, 1, 2], rows.Select(x => x.Seq!.Value));
        Assert.All(rows, row => Assert.Equal(
            (PostgresFixture.TenantId, "form", "recorded", "Ada", "{}", (Guid?)null, rows[0].At, rows[0].VisitorId, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
            (row.TenantId, row.Entity, row.Action, row.Label, row.ChangesJson, row.UserId, row.At, row.VisitorId, row.ClientAt!.Value)));
        Assert.True(JsonEquals(JsonNode.Parse(rows[1].PayloadJson!), """{"name":"q1","value":"secret answer"}"""));
        Assert.NotNull(rows[0].VisitorId);
    }

    [Fact]
    public async Task A_resent_batch_and_a_taken_seq_add_no_rows()
    {
        var form = await SeedForm();
        var batch = new { commands = new[] { Event(0, "StartForm", new { data = new { } }), Event(1) } };
        Assert.Equal(204, (int)(await Client.PostAsJsonAsync(Events(form.ShareToken), batch)).StatusCode);
        Assert.Equal(204, (int)(await Client.PostAsJsonAsync(Events(form.ShareToken), batch)).StatusCode);
        var taken = new { commands = new[] { Event(1, payload: new { name = "q1", value = "other" }) } };
        Assert.Equal(409, (int)(await Client.PostAsJsonAsync(Events(form.ShareToken), taken)).StatusCode);

        Assert.Equal([0, 1], (await Respondent(form.Id)).Select(x => x.Seq!.Value));
    }

    [Fact]
    public async Task A_submit_is_one_row_with_the_visitor_and_without_answers()
    {
        var form = await SeedForm();
        var r = await Anonymous.PatchAsJsonAsync($"{Public}/forms/by-token/{form.ShareToken}/submit",
            new { answers = new { q1 = "secret answer" }, metrics = new { score = 42 } });
        Assert.Equal(200, (int)r.StatusCode);

        await using var db = Db();
        var row = Assert.Single(await db.CommandLog.Where(x => x.EntityId == form.Id).ToListAsync());
        var saved = await db.Forms.SingleAsync(x => x.Id == form.Id);
        Assert.Equal(("SubmitForm", "form", "updated", "Ada", (Guid?)null, (int?)null, (string?)null),
            (row.Command, row.Entity, row.Action, row.Label, row.UserId, row.Seq, row.PayloadJson));
        Assert.Equal(saved.SubmittedAt, row.At);
        Assert.NotNull(row.VisitorId);
        Assert.True(JsonEquals(JsonNode.Parse(row.ChangesJson), """{"answers":{},"metrics":{}}"""));
    }

    [Fact]
    public async Task A_second_submit_adds_no_row()
    {
        var form = await SeedForm();
        var submit = $"{Public}/forms/by-token/{form.ShareToken}/submit";
        Assert.Equal(200, (int)(await Anonymous.PatchAsJsonAsync(submit, new { answers = new { } })).StatusCode);
        Assert.Equal(409, (int)(await Anonymous.PatchAsJsonAsync(submit, new { answers = new { } })).StatusCode);

        await using var db = Db();
        Assert.Equal(1, await db.CommandLog.CountAsync(x => x.EntityId == form.Id));
    }

    [Fact]
    public async Task A_visitor_create_is_a_visitor_row_of_the_change_history()
    {
        var type = await Seed(NewType());
        var r = await Anonymous.PostAsJsonAsync($"{Public}/forms", new { formTypeId = type.Id, name = "Visitor form" });
        Assert.Equal(201, (int)r.StatusCode);
        var id = (Guid)(await Body(r))["id"]!;

        await using var db = Db();
        var row = Assert.Single(await db.CommandLog.ToListAsync());
        Assert.Equal(("CreateForm", id, "created", (Guid?)null, PostgresFixture.TenantId), (row.Command, row.EntityId, row.Action, row.UserId, row.TenantId));
        Assert.NotNull(row.VisitorId);
        Assert.Equal(0, (int)(await Body(await Client.GetAsync("/api/command-log")))["total"]!);
        Assert.Equal(id, (Guid)(await Body(await Client.GetAsync("/api/command-log?kind=visitor")))["items"]![0]!["entityId"]!);
    }

    [Fact]
    public async Task Deleting_a_form_or_its_type_deletes_its_answers_from_the_log_and_keeps_the_history()
    {
        var type = await Seed(NewType());
        var other = await Seed(NewType("Other"));
        var ids = new List<Guid>();
        foreach (var t in new[] { type.Id, type.Id, other.Id })
        {
            var body = await Body(await Client.PostAsJsonAsync("/api/forms", new { formTypeId = t }));
            ids.Add((Guid)body["id"]!);
            var batch = new { commands = new[] { Event(0, "StartForm", new { data = new { } }), Event(1, payload: new { name = "q1", value = "secret answer" }) } };
            Assert.Equal(204, (int)(await Anonymous.PostAsJsonAsync(Events((Guid)body["shareToken"]!), batch)).StatusCode);
        }

        Assert.Equal(204, (int)(await Client.DeleteAsync($"/api/forms/{ids[0]}")).StatusCode);
        Assert.Equal(204, (int)(await Client.DeleteAsync($"/api/form-types/{other.Id}")).StatusCode);

        await using var db = Db();
        Assert.Equal([(ids[1], 0), (ids[1], 1)],
            (await db.RespondentLog.OrderBy(x => x.Seq).ToListAsync()).Select(x => (x.EntityId, x.Seq!.Value)));
        var history = await db.CommandLog.Where(x => x.UserId != null).Select(x => x.Command).ToListAsync();
        Assert.Equal(["CreateForm", "CreateForm", "CreateForm", "DeleteForm", "DeleteFormType"], history.Order());
    }

    [Fact]
    public async Task The_migration_copies_form_events_into_command_log()
    {
        var cs = await Fx.CreateDatabaseAsync("respondent_commands_copy");
        var options = new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql(cs).Options;
        var visitor = Guid.NewGuid();
        Guid owners, visitors;
        await using (var db = new TenantDbContext(options))
        {
            await db.GetService<IMigrator>().MigrateAsync("20261220082913_AddCommandLog");
            // form_types and forms are the same in both migrations, so the model can write them;
            // form_events and command_log are not, so their rows are SQL.
            var type = new FormType { Title = "Type", TenantId = PostgresFixture.TenantId };
            var owner = new Form { FormType = type, Name = "Owner's" };
            var other = new Form { FormType = type, Name = "Visitor's" };
            db.AddRange(owner, other);
            await db.SaveChangesAsync();
            (owners, visitors) = (owner.Id, other.Id);
            var at = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO form_events (form_id, seq, type, payload_json, client_at, server_at, visitor_id) VALUES
                ({owners}, NULL, 'created', {"{}"}::jsonb, {at}, {at}, {visitor}),
                ({visitors}, NULL, 'created', {"{}"}::jsonb, {at}, {at}, {visitor}),
                ({owners}, 0, 'started', {"""{"data":{}}"""}::jsonb, {at}, {at.AddSeconds(1)}, {visitor}),
                ({owners}, 1, 'value_changed', {"""{"name":"q1","value":"a"}"""}::jsonb, {at.AddSeconds(2)}, {at.AddSeconds(3)}, {visitor}),
                ({owners}, NULL, 'submitted', {"{}"}::jsonb, {at.AddSeconds(4)}, {at.AddSeconds(4)}, {visitor})
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO command_log (id, tenant_id, at, user_id, command, entity, entity_id, action, label, changes_json)
                VALUES ({Guid.CreateVersion7()}, {PostgresFixture.TenantId}, {at}, {Guid.NewGuid()}, 'CreateForm', 'form', {owners}, 'created', 'Owner''s', {"{}"}::jsonb)
                """);
            await db.Database.MigrateAsync();
        }

        await using var after = new TenantDbContext(options);
        var rows = await after.CommandLog.OrderBy(x => x.Id).ToListAsync();
        Assert.Equal(
            [("owner", "ChangeAnswer", "recorded", false), ("owner", "CreateForm", "created", true), ("owner", "StartForm", "recorded", false),
             ("owner", "SubmitForm", "updated", false), ("visitor", "CreateForm", "created", false)],
            rows.Select(x => (x.EntityId == owners ? "owner" : "visitor", x.Command, x.Action, x.UserId is not null)).Order());
        var answer = rows.Single(x => x.Seq == 1);
        Assert.Equal((new DateTime(2026, 1, 1, 0, 0, 2, DateTimeKind.Utc), new DateTime(2026, 1, 1, 0, 0, 3, DateTimeKind.Utc), visitor, "Owner's"),
            (answer.ClientAt, answer.At, answer.VisitorId, answer.Label));
        Assert.True(JsonEquals(JsonNode.Parse(answer.PayloadJson!), """{"name":"q1","value":"a"}"""));
        Assert.All(rows, x => Assert.Equal(PostgresFixture.TenantId, x.TenantId));
        // Version 7 ids from server_at keep the time order.
        var copied = rows.Where(x => x.UserId is null).ToList();
        Assert.Equal(copied.OrderBy(x => x.At).Select(x => x.Id), copied.OrderBy(x => x.Id).Select(x => x.Id));
        Assert.All(copied, x => Assert.Equal(7, x.Id.Version));
    }

    [Fact]
    public async Task Rolling_back_the_drop_refills_form_events_from_command_log()
    {
        var cs = await Fx.CreateDatabaseAsync("respondent_commands_down");
        var options = new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql(cs).Options;
        var visitor = Guid.NewGuid();
        await using var db = new TenantDbContext(options);
        await db.Database.MigrateAsync();
        var form = new Form { FormType = new FormType { Title = "Type", TenantId = PostgresFixture.TenantId }, Name = "Ada" };
        db.Add(form);
        await db.SaveChangesAsync();
        var at = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        db.CommandLog.AddRange(
            Row("CreateForm", "created", at),
            Row("StartForm", "recorded", at.AddSeconds(1), 0, """{"data":{}}"""),
            Row("ChangeAnswer", "recorded", at.AddSeconds(2), 1, """{"name":"q1","value":"a"}"""),
            Row("SubmitForm", "updated", at.AddSeconds(3)));
        await db.SaveChangesAsync();

        await db.GetService<IMigrator>().MigrateAsync("20261222101357_DeleteRespondentLogWithForm");

        var events = await db.Database.SqlQuery<RefilledEvent>($"""
            SELECT seq, type, payload_json::text AS payload_json, server_at, visitor_id FROM form_events ORDER BY server_at
            """).ToListAsync();
        Assert.Equal(
            [(null, "created", at), (0, "started", at.AddSeconds(1)), (1, "value_changed", at.AddSeconds(2)), (null, "submitted", at.AddSeconds(3))],
            events.Select(e => (e.Seq, e.Type, e.ServerAt)));
        Assert.All(events, e => Assert.Equal(visitor, e.VisitorId));
        Assert.True(JsonEquals(events[2].PayloadJson, """{"name":"q1","value":"a"}"""));

        CommandLogEntry Row(string command, string action, DateTime when, int? seq = null, string? payload = null) => new()
        {
            TenantId = PostgresFixture.TenantId, At = when, VisitorId = visitor, Command = command, Entity = "form",
            EntityId = form.Id, Action = action, Label = "Ada", ChangesJson = "{}", Seq = seq, ClientAt = seq is null ? null : when,
            PayloadJson = payload,
        };
    }

    private sealed record RefilledEvent(int? Seq, string Type, string PayloadJson, DateTime ServerAt, Guid? VisitorId);

    // A page loaded before issue #31 Phase 3 still calls the old routes. It is told to reload.
    [Fact]
    public async Task The_old_event_routes_are_gone()
    {
        var form = await SeedForm();
        var old = $"{Public}/forms/by-token/{form.ShareToken}/events";
        var batch = new { events = new[] { new { seq = 0, type = "started", at = "2026-01-01T00:00:00Z", payload = new { } } } };

        foreach (var r in new[]
        {
            await Anonymous.PostAsJsonAsync(old, batch),
            await Anonymous.GetAsync(old),
            await Anonymous.GetAsync($"{old}/stream"),
            await Client.GetAsync($"/api/forms/{form.Id}/events"),
        })
            await AssertProblem(r, 410, "This page is out of date. Reload it to go on.");
        Assert.Empty(await Respondent(form.Id));
    }
}
