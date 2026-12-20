using System.Data.Common;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Data;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace FormBuilder.Tests;

// The change history of owner edits (issue #26): CommandAudit and GET /api/command-log.
public class CommandLogTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string Log = "/api/command-log";
    private const string FormTypes = "/api/form-types";

    private static readonly string Owner = PostgresFixture.OwnerId.ToString();

    private async Task<JsonArray> LogRows(string query = "") => await Rows(await Client.GetAsync(Log + query));

    private async Task<Guid> CreateType(string title = "Intake", HttpClient? client = null)
    {
        var r = await (client ?? Client).PostAsJsonAsync(FormTypes, new { title, formJson = new { pages = Array.Empty<object>() } });
        Assert.Equal(201, (int)r.StatusCode);
        return (Guid)(await Body(r))["id"]!;
    }

    [Fact]
    public async Task Create_writes_one_row_with_the_new_values()
    {
        var id = await CreateType();

        var row = Assert.Single(await LogRows());
        Assert.Equal(
            ["id", "at", "userId", "command", "entity", "entityId", "action", "label", "changes", "exists"],
            row!.AsObject().Select(p => p.Key));
        Assert.Equal(Owner, (string?)row["userId"]);
        Assert.Equal("CreateFormType", (string?)row["command"]);
        Assert.Equal("form_type", (string?)row["entity"]);
        Assert.Equal(id, (Guid)row["entityId"]!);
        Assert.Equal("created", (string?)row["action"]);
        Assert.Equal("Intake", (string?)row["label"]);
        Assert.True((bool)row["exists"]!);
        Assert.Equal("""{"title":{"to":"Intake"},"formJson":{"toBytes":12},"isPublic":{"to":"true"}}""", row["changes"]!.ToJsonString());
    }

    [Fact]
    public async Task Update_logs_old_and_new_values_and_only_the_sizes_of_form_json()
    {
        var type = await Seed(NewType("Before", """{"pages":[]}"""));

        var r = await Patch($"{FormTypes}/{type.Id}", new { title = "After", formJson = new { title = "secret question text" } });
        Assert.Equal(200, (int)r.StatusCode);

        var row = Assert.Single(await LogRows());
        Assert.Equal("UpdateFormType", (string?)row!["command"]);
        Assert.Equal("updated", (string?)row["action"]);
        Assert.Equal("After", (string?)row["label"]);
        Assert.Equal("""{"title":{"from":"Before","to":"After"},"formJson":{"fromBytes":13,"toBytes":32}}""", row["changes"]!.ToJsonString());
        await using var db = Db();
        Assert.DoesNotContain("secret", (await db.CommandLog.SingleAsync()).ChangesJson);
    }

    [Fact]
    public async Task Access_switch_is_logged()
    {
        var type = await Seed(NewType());

        await Patch($"{FormTypes}/{type.Id}", new { isPublic = false });

        Assert.Equal("""{"isPublic":{"from":"true","to":"false"}}""", (await LogRows()).Single()!["changes"]!.ToJsonString());
    }

    [Fact]
    public async Task A_save_that_changes_nothing_writes_no_row()
    {
        var type = await Seed(NewType("Same", """{"pages":[]}"""));

        var r = await Patch($"{FormTypes}/{type.Id}", new { title = "Same", formJson = new { pages = Array.Empty<object>() }, isPublic = true });

        Assert.Equal(200, (int)r.StatusCode);
        Assert.Empty(await LogRows());
    }

    [Fact]
    public async Task Delete_logs_the_title_it_had_and_the_row_no_longer_exists()
    {
        var type = await Seed(NewType("Gone soon"));

        Assert.Equal(204, (int)(await Client.DeleteAsync($"{FormTypes}/{type.Id}")).StatusCode);

        var row = Assert.Single(await LogRows());
        Assert.Equal("DeleteFormType", (string?)row!["command"]);
        Assert.Equal("deleted", (string?)row["action"]);
        Assert.Equal("Gone soon", (string?)row["label"]);
        Assert.Equal(type.Id, (Guid)row["entityId"]!);
        Assert.Equal("{}", row["changes"]!.ToJsonString());
        Assert.False((bool)row["exists"]!);
    }

    [Fact]
    public async Task Failed_writes_leave_no_row()
    {
        var missing = Guid.NewGuid();
        await AssertProblem(await Patch($"{FormTypes}/{missing}", new { title = "x" }), 404, "Form type not found.");
        await AssertProblem(await Client.DeleteAsync($"{FormTypes}/{missing}"), 404, "Form type not found.");
        Assert.Equal(400, (int)(await Client.PostAsJsonAsync(FormTypes, new { title = "" })).StatusCode);

        await using var db = Db();
        Assert.Equal(0, await db.CommandLog.CountAsync());
    }

    [Fact]
    public async Task Another_tenants_row_is_not_found_and_not_logged()
    {
        var (other, _) = await OtherTenant();
        var type = await Seed(NewType("Mine"));

        await AssertProblem(await other.SendAsync(new HttpRequestMessage(HttpMethod.Patch, $"{FormTypes}/{type.Id}") { Content = JsonContent.Create(new { title = "Theirs" }) }),
            404, "Form type not found.");
        await CreateType("Theirs", other);

        Assert.Single(await Rows(await other.GetAsync(Log)));
        Assert.Empty(await LogRows());
    }

    [Fact]
    public async Task Stray_rows_of_another_tenant_stay_hidden()
    {
        await using (var db = Db())
        {
            db.CommandLog.Add(new CommandLogEntry { TenantId = Guid.NewGuid(), UserId = Guid.NewGuid(), Command = "CreateFormType", Entity = "form_type", Action = "created" });
            await db.SaveChangesAsync();
        }

        Assert.Empty(await LogRows());
    }

    [Fact]
    public async Task When_the_log_row_cannot_be_written_the_edit_is_rolled_back()
    {
        var type = await Seed(NewType("Kept"));
        using var client = Fx.OwnerClient(Fx.Hosts.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.ConfigureDbContext<TenantDbContext>(o => o.AddInterceptors(new FailingLogInsert())))));

        var r = await client.SendAsync(new HttpRequestMessage(HttpMethod.Patch, $"{FormTypes}/{type.Id}") { Content = JsonContent.Create(new { title = "Lost" }) });

        Assert.Equal(500, (int)r.StatusCode);
        await using var db = Db();
        Assert.Equal("Kept", (await db.FormTypes.SingleAsync()).Title);
        Assert.Equal(0, await db.CommandLog.CountAsync());
    }

    [Fact]
    public async Task A_patch_costs_one_more_statement()
    {
        var type = await Seed(NewType("Counted"));
        var counter = new StatementCounter();
        using var client = Fx.OwnerClient(Fx.Hosts.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.ConfigureDbContext<TenantDbContext>(o => o.AddInterceptors(counter)))));

        var r = await client.SendAsync(new HttpRequestMessage(HttpMethod.Patch, $"{FormTypes}/{type.Id}") { Content = JsonContent.Create(new { title = "Recounted" }) });

        Assert.Equal(200, (int)r.StatusCode);
        // SELECT the type, UPDATE it, INSERT the log row.
        Assert.Equal(["SELECT", "UPDATE", "INSERT"], counter.Statements.Select(s => s.TrimStart().Split(' ')[0]));
    }

    [Fact]
    public async Task Each_user_of_the_tenant_is_named()
    {
        var colleague = await ColleagueClient();
        var type = await Seed(NewType());
        await Patch($"{FormTypes}/{type.Id}", new { title = "By owner" });
        await colleague.SendAsync(new HttpRequestMessage(HttpMethod.Patch, $"{FormTypes}/{type.Id}") { Content = JsonContent.Create(new { title = "By colleague" }) });
        await using var auth = AuthDb();
        var colleagueId = (await auth.Users.SingleAsync(u => u.Email == ColleagueEmail)).Id;

        var rows = await LogRows();

        Assert.Equal([colleagueId.ToString(), Owner], rows.Select(x => (string)x!["userId"]!));
        Assert.Equal(["By colleague", "By owner"], rows.Select(x => (string)x!["label"]!));
        Assert.Equal(["By colleague"], (await LogRows($"?userId={colleagueId}")).Select(x => (string)x!["label"]!));
    }

    [Fact]
    public async Task Filters_order_and_search()
    {
        var a = await CreateType("Alpha");
        await CreateType("Beta");
        await Patch($"{FormTypes}/{a}", new { title = "Alpha 2" });

        Assert.Equal(["Alpha 2", "Beta", "Alpha"], (await LogRows()).Select(x => (string)x!["label"]!));
        Assert.Equal(["Alpha", "Beta", "Alpha 2"], (await LogRows("?sort=at")).Select(x => (string)x!["label"]!));
        Assert.Equal(["Alpha 2", "Alpha"], (await LogRows($"?entity=form_type&entityId={a}")).Select(x => (string)x!["label"]!));
        Assert.Equal(["Beta"], (await LogRows("?search=bet")).Select(x => (string)x!["label"]!));
        Assert.Empty(await LogRows("?entity=battery"));
        var page = await Body(await Client.GetAsync(Log + "?pageSize=2&page=2"));
        Assert.Equal(3, (int)page["total"]!);
        Assert.Equal(["Alpha"], page["items"]!.AsArray().Select(x => (string)x!["label"]!));
    }

    [Fact]
    public async Task Invalid_filters_are_refused()
    {
        var errors = await Errors(await Client.GetAsync(Log + "?entity=user&sort=label"));
        Assert.Equal("Entity is one of: form_type, battery_type, form, battery.", (string?)errors["entity"]![0]);
        Assert.Equal("Sort by one of: at. Put \"-\" in front for descending order.", (string?)errors["sort"]![0]);
    }

    [Fact]
    public async Task Needs_a_session()
    {
        Assert.Equal(401, (int)(await Anonymous.GetAsync(Log)).StatusCode);
    }

    // Visitors have no identity to record, and AppendFormEvents runs every few hundred ms. The
    // respondent history is form_events.
    private static readonly string[] VisitorCommands = ["SubmitForm", "AppendFormEvents", "RenameFormByToken", "RenameBatteryByToken"];

    [Fact]
    public void Every_command_is_audited_or_a_visitor_command()
    {
        var commands = typeof(CommandDispatcher).Assembly.GetTypes()
            .Where(t => t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICommand<>)))
            .ToList();

        Assert.Equal(15, commands.Count);
        Assert.Equal(
            ["CreateBattery", "CreateBatteryType", "CreateForm", "CreateFormType", "DeleteBattery", "DeleteBatteryType", "DeleteForm",
             "DeleteFormType", "UpdateBatteryType", "UpdateForm", "UpdateFormType"],
            commands.Where(t => typeof(IAuditedCommand).IsAssignableFrom(t)).Select(t => t.Name).Order());
        Assert.Equal(VisitorCommands.Order(), commands.Where(t => !typeof(IAuditedCommand).IsAssignableFrom(t)).Select(t => t.Name).Order());
    }

    [Fact]
    public async Task Battery_types_are_logged_with_their_form_types()
    {
        var a = await Seed(NewType("A"));
        var b = await Seed(NewType("B"));
        var created = await Body(await Client.PostAsJsonAsync("/api/battery-types", new { title = "Intake", formTypeIds = new[] { a.Id } }));
        var id = (Guid)created["id"]!;
        await Patch($"/api/battery-types/{id}", new { description = "First visit", formTypeIds = new[] { a.Id, b.Id } });
        await Client.DeleteAsync($"/api/battery-types/{id}");

        var rows = await LogRows("?entity=battery_type");

        Assert.Equal(["DeleteBatteryType", "UpdateBatteryType", "CreateBatteryType"], rows.Select(x => (string)x!["command"]!));
        Assert.All(rows, x => Assert.Equal(id, (Guid)x!["entityId"]!));
        Assert.True(JsonEquals(rows[2]!["changes"], $$$"""{"title":{"to":"Intake"},"formTypeIds":{"to":"{{{a.Id}}}"}}"""), rows[2]!["changes"]!.ToJsonString());
        Assert.True(JsonEquals(rows[1]!["changes"], $$$"""{"description":{"to":"First visit"},"formTypeIds":{"from":"{{{a.Id}}}","to":"{{{a.Id}}},{{{b.Id}}}"}}"""), rows[1]!["changes"]!.ToJsonString());
        Assert.Equal("Intake", (string?)rows[0]!["label"]);
    }

    [Fact]
    public async Task An_owners_battery_is_one_row_and_a_visitors_none()
    {
        var type = await Seed(NewType());
        var batteryType = await Seed(new BatteryType { Title = "Pair", FormTypeIds = [type.Id, type.Id] });

        var r = await Client.PostAsJsonAsync("/api/batteries", new { batteryTypeId = batteryType.Id, name = "Ada" });
        Assert.Equal(201, (int)r.StatusCode);
        var id = (Guid)(await Body(r))["id"]!;
        Assert.Equal(201, (int)(await Anonymous.PostAsJsonAsync($"{Public}/batteries", new { batteryTypeId = batteryType.Id })).StatusCode);

        var row = Assert.Single(await LogRows());
        Assert.Equal(("CreateBattery", "battery", id), ((string)row!["command"]!, (string)row["entity"]!, (Guid)row["entityId"]!));
        Assert.True(JsonEquals(row["changes"], $$$"""{"batteryTypeId":{"to":"{{{batteryType.Id}}}"},"name":{"to":"Ada"}}"""), row["changes"]!.ToJsonString());
        await using var db = Db();
        Assert.Equal(4, await db.Forms.CountAsync());

        Assert.Equal(204, (int)(await Client.DeleteAsync($"/api/batteries/{id}")).StatusCode);
        Assert.Equal(["DeleteBattery", "CreateBattery"], (await LogRows()).Select(x => (string)x!["command"]!));
    }

    [Fact]
    public async Task Forms_are_logged_and_their_answers_never_are()
    {
        var type = await Seed(NewType());
        var other = await Seed(NewType("Other"));
        var created = await Client.PostAsJsonAsync("/api/forms", new { formTypeId = type.Id, name = "Ada", answers = new { mood = "secret answer" } });
        var id = (Guid)(await Body(created))["id"]!;
        await Patch($"/api/forms/{id}", new { name = "Ada L", formTypeId = other.Id, answers = new { mood = "another secret" }, metrics = new { score = 42 } });
        Assert.Equal(201, (int)(await Anonymous.PostAsJsonAsync($"{Public}/forms", new { formTypeId = type.Id })).StatusCode);
        await Client.DeleteAsync($"/api/forms/{id}");

        var rows = await LogRows();

        Assert.Equal(["DeleteForm", "UpdateForm", "CreateForm"], rows.Select(x => (string)x!["command"]!));
        Assert.True(JsonEquals(rows[2]!["changes"], $$$"""{"formTypeId":{"to":"{{{type.Id}}}"},"name":{"to":"Ada"}}"""), rows[2]!["changes"]!.ToJsonString());
        Assert.True(JsonEquals(rows[1]!["changes"], $$$"""{"formTypeId":{"from":"{{{type.Id}}}","to":"{{{other.Id}}}"},"name":{"from":"Ada","to":"Ada L"},"answers":{},"metrics":{}}"""), rows[1]!["changes"]!.ToJsonString());
        Assert.Equal("Ada L", (string?)rows[0]!["label"]);
        await using var db = Db();
        var stored = string.Join("", await db.CommandLog.Select(x => x.ChangesJson).ToListAsync());
        Assert.DoesNotContain("secret", stored);
        // The number, not "42": the ids in the changes are random and often hold that text.
        Assert.DoesNotContain(":42", stored);
    }

    private sealed class FailingLogInsert : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default) =>
            command.CommandText.Contains("INSERT INTO command_log")
                ? throw new InvalidOperationException("The log is full.")
                : base.ReaderExecutingAsync(command, eventData, result, ct);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default) =>
            command.CommandText.Contains("INSERT INTO command_log")
                ? throw new InvalidOperationException("The log is full.")
                : base.NonQueryExecutingAsync(command, eventData, result, ct);
    }

    private sealed class StatementCounter : DbCommandInterceptor
    {
        public readonly List<string> Statements = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
        {
            lock (Statements) Statements.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, ct);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            lock (Statements) Statements.Add(command.CommandText);
            return base.NonQueryExecutingAsync(command, eventData, result, ct);
        }
    }
}
