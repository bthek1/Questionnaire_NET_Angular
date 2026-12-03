using System.Data.Common;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using QuestionnaireBuilder.Api.Data;

namespace QuestionnaireBuilder.Api.Tests;

public class BatteryTypeTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string List = "/api/battery-types/";
    private static string Detail(Guid id) => $"/api/battery-types/{id}/";

    [Fact]
    public async Task List_empty() =>
        Assert.Equal("[]", (await Body(await Client.GetAsync(List))).ToJsonString());

    [Fact]
    public async Task Create_returns_exact_fields()
    {
        var qt = Guid.NewGuid().ToString();
        var r = await Client.PostAsJsonAsync(List, new { title = "BT1", questionnaireTypeIds = new[] { qt } });
        Assert.Equal(201, (int)r.StatusCode);
        var body = (await Body(r)).AsObject();
        Assert.Equal(["id", "title", "description", "questionnaireTypeIds", "createdAt", "updatedAt"], body.Select(p => p.Key));
        Assert.Null(body["description"]);
        Assert.True(JsonEquals(body["questionnaireTypeIds"], $"[\"{qt}\"]"));
        await using var db = Db();
        Assert.Equal(1, await db.BatteryTypes.CountAsync());
    }

    [Fact]
    public async Task Create_defaults_ids_to_empty_list_and_requires_title()
    {
        Assert.True(JsonEquals((await Body(await Client.PostAsJsonAsync(List, new { title = "T" })))["questionnaireTypeIds"], "[]"));
        var bad = await Client.PostAsJsonAsync(List, new { description = "x" });
        Assert.Equal(400, (int)bad.StatusCode);
        Assert.NotNull((await Body(bad))["title"]);
    }

    [Fact]
    public async Task Retrieve_patch_delete()
    {
        var bt = await Seed(new BatteryType { Title = "Old Title" });
        Assert.Equal(bt.Id.ToString(), (string?)(await Body(await Client.GetAsync(Detail(bt.Id))))["id"]);

        var patched = await Body(await Patch(Detail(bt.Id), new { title = "New Title", description = (string?)null }));
        Assert.Equal("New Title", (string?)patched["title"]);

        Assert.Equal(204, (int)(await Client.DeleteAsync(Detail(bt.Id))).StatusCode);
        Assert.Equal(404, (int)(await Client.GetAsync(Detail(bt.Id))).StatusCode);
    }

    [Fact]
    public async Task Delete_cascades_to_batteries()
    {
        var bt = await Seed(new BatteryType { Title = "BT" });
        await Seed(new Battery { BatteryTypeId = bt.Id });
        await Client.DeleteAsync(Detail(bt.Id));
        await using var db = Db();
        Assert.False(await db.Batteries.AnyAsync());
    }
}

public class BatteryTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string List = "/api/batteries/";
    private static string Detail(Guid id) => $"/api/batteries/{id}/";
    private static string ByToken(Guid t) => $"/api/batteries/by-token/{t}/";

    private async Task<(BatteryType Bt, QuestionnaireType A, QuestionnaireType B)> SetupTwo()
    {
        var a = await Seed(NewType("Survey A"));
        var b = await Seed(NewType("Survey B"));
        var bt = await Seed(new BatteryType { Title = "Two Survey Battery", QuestionnaireTypeIds = $"[\"{a.Id}\", \"{b.Id}\"]" });
        return (bt, a, b);
    }

    private async Task<Guid> CreateBattery(Guid typeId, string? name = null)
    {
        var r = await Client.PostAsJsonAsync(List, new { battery_type = typeId, name });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return Guid.Parse((string)(await Body(r))["id"]!);
    }

    [Fact]
    public async Task List_empty() =>
        Assert.Equal("[]", (await Body(await Client.GetAsync(List))).ToJsonString());

    [Fact]
    public async Task Create_builds_ordered_slots_and_returns_exact_fields()
    {
        var (bt, a, b) = await SetupTwo();
        var r = await Client.PostAsJsonAsync(List, new { battery_type = bt.Id, name = "Run 1" });
        Assert.Equal(201, (int)r.StatusCode);
        var body = (await Body(r)).AsObject();
        Assert.Equal(
            ["id", "batteryTypeId", "batteryTypeName", "name", "shareToken", "questionnaires", "isComplete", "createdAt", "updatedAt"],
            body.Select(p => p.Key));
        Assert.Equal("Run 1", (string?)body["name"]);
        Assert.Equal("Two Survey Battery", (string?)body["batteryTypeName"]);
        Assert.False((bool)body["isComplete"]!);

        var slots = body["questionnaires"]!.AsArray();
        Assert.Equal(["order", "questionnaireId", "shareToken", "questionnaireTypeName", "submittedAt"], slots[0]!.AsObject().Select(p => p.Key));
        Assert.Equal([0, 1], slots.Select(s => (int)s!["order"]!));
        Assert.Equal([a.Title, b.Title], slots.Select(s => (string)s!["questionnaireTypeName"]!));

        await using var db = Db();
        var id = Guid.Parse((string)body["id"]!);
        Assert.Equal([0, 1], await db.Questionnaires.Where(q => q.BatteryId == id).OrderBy(q => q.BatteryOrder).Select(q => q.BatteryOrder!.Value).ToListAsync());
    }

    [Fact]
    public async Task Create_accepts_camel_case_key_and_defaults_name()
    {
        var (bt, _, _) = await SetupTwo();
        var body = await Body(await Client.PostAsJsonAsync(List, new { batteryType = bt.Id }));
        Assert.Equal("", (string?)body["name"]);
    }

    [Fact]
    public async Task Create_with_no_types_gives_incomplete_empty_battery()
    {
        var bt = await Seed(new BatteryType { Title = "Empty" });
        var body = await Body(await Client.GetAsync(Detail(await CreateBattery(bt.Id))));
        Assert.Empty(body["questionnaires"]!.AsArray());
        Assert.False((bool)body["isComplete"]!);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"battery_type": "nope"}""")]
    [InlineData("""{"battery_type": "6b0f5e8e-3c1a-4a52-9d55-1c2f1e7b9a10"}""")]
    public async Task Create_unknown_battery_type_returns_404(string payload)
    {
        var r = await Client.PostAsync(List, new StringContent(payload, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(404, (int)r.StatusCode);
    }

    [Fact]
    public async Task Create_with_unknown_questionnaire_type_returns_400_and_writes_nothing()
    {
        var a = await Seed(NewType("A"));
        var bt = await Seed(new BatteryType { Title = "Broken", QuestionnaireTypeIds = $"[\"{a.Id}\", \"{Guid.NewGuid()}\", \"junk\"]" });
        var r = await Client.PostAsJsonAsync(List, new { battery_type = bt.Id });
        Assert.Equal(400, (int)r.StatusCode);
        Assert.Equal(2, (await Body(r))["questionnaireTypeIds"]!.AsArray().Count);
        await using var db = Db();
        Assert.False(await db.Batteries.AnyAsync());
        Assert.False(await db.Questionnaires.AnyAsync());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("\"abc\"")]
    public async Task Create_with_non_list_type_ids_returns_400_and_writes_nothing(string ids)
    {
        var bt = await Seed(new BatteryType { Title = "Odd", QuestionnaireTypeIds = ids });
        var r = await Client.PostAsJsonAsync(List, new { battery_type = bt.Id });
        Assert.Equal(400, (int)r.StatusCode);
        Assert.Equal("Battery type questionnaireTypeIds must be a list.", (string?)(await Body(r))["questionnaireTypeIds"]![0]);
        await using var db = Db();
        Assert.False(await db.Batteries.AnyAsync());
    }

    [Fact]
    public async Task Is_complete_only_when_every_slot_is_submitted()
    {
        var (bt, _, _) = await SetupTwo();
        var id = await CreateBattery(bt.Id);
        await using (var db = Db())
        {
            await db.Questionnaires.Where(q => q.BatteryOrder == 0).ExecuteUpdateAsync(s => s.SetProperty(q => q.SubmittedAt, Clock.UtcNow()));
        }
        Assert.False((bool)(await Body(await Client.GetAsync(Detail(id))))["isComplete"]!);

        await using (var db = Db())
        {
            await db.Questionnaires.ExecuteUpdateAsync(s => s.SetProperty(q => q.SubmittedAt, Clock.UtcNow()));
        }
        Assert.True((bool)(await Body(await Client.GetAsync(Detail(id))))["isComplete"]!);
    }

    [Fact]
    public async Task Slots_are_ordered_by_battery_order_not_insert_order()
    {
        var a = await Seed(NewType("A"));
        var b = await Seed(NewType("B"));
        var bt = await Seed(new BatteryType { Title = "BT" });
        var battery = await Seed(new Battery { BatteryTypeId = bt.Id });
        await Seed(new Questionnaire { QuestionnaireTypeId = b.Id, BatteryId = battery.Id, BatteryOrder = 1 });
        await Seed(new Questionnaire { QuestionnaireTypeId = a.Id, BatteryId = battery.Id, BatteryOrder = 0 });
        var slots = (await Body(await Client.GetAsync(Detail(battery.Id))))["questionnaires"]!.AsArray();
        Assert.Equal(["A", "B"], slots.Select(s => (string)s!["questionnaireTypeName"]!));
    }

    [Fact]
    public async Task By_token_returns_battery_with_slots()
    {
        var (bt, _, _) = await SetupTwo();
        var id = await CreateBattery(bt.Id, "Test");
        await using var db = Db();
        var token = await db.Batteries.Where(x => x.Id == id).Select(x => x.ShareToken).SingleAsync();
        var body = await Body(await Client.GetAsync(ByToken(token)));
        Assert.Equal(id.ToString(), (string?)body["id"]);
        Assert.Equal(2, body["questionnaires"]!.AsArray().Count);
    }

    [Fact]
    public async Task By_token_unknown_returns_404() =>
        Assert.Equal(404, (int)(await Client.GetAsync(ByToken(Guid.Empty))).StatusCode);

    [Fact]
    public async Task Delete_keeps_questionnaires_with_null_battery()
    {
        var (bt, _, _) = await SetupTwo();
        var id = await CreateBattery(bt.Id);
        Assert.Equal(204, (int)(await Client.DeleteAsync(Detail(id))).StatusCode);
        await using var db = Db();
        Assert.False(await db.Batteries.AnyAsync());
        Assert.Equal(2, await db.Questionnaires.CountAsync(q => q.BatteryId == null));
    }

    [Fact]
    public async Task Patch_and_put_not_allowed()
    {
        var bt = await Seed(new BatteryType { Title = "BT" });
        var id = await CreateBattery(bt.Id);
        Assert.Equal(405, (int)(await Patch(Detail(id), new { name = "x" })).StatusCode);
        Assert.Equal(405, (int)(await Client.PutAsJsonAsync(Detail(id), new { name = "x" })).StatusCode);
    }

    [Fact]
    public async Task List_uses_one_query_regardless_of_battery_count()
    {
        var (bt, _, _) = await SetupTwo();
        for (var i = 0; i < 5; i++) await CreateBattery(bt.Id);

        var counter = new QueryCounter();
        using var client = Fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.ConfigureDbContext<AppDbContext>(o => o.AddInterceptors(counter)))).CreateClient();
        var body = (await Body(await client.GetAsync(List))).AsArray();

        Assert.Equal(5, body.Count);
        Assert.Equal(1, counter.Count);
    }

    private sealed class QueryCounter : DbCommandInterceptor
    {
        public int Count;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Count);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
