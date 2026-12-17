using System.Text.Json.Nodes;
using FormBuilder.FormApi.Data;

namespace FormBuilder.Tests;

// Paging, order and filters of GET /api/batteries. FormListTests covers the shared rules.
public class BatteryListTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string Url = "/api/batteries";
    private static readonly DateTime Time = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private Task<JsonNode> Get(string query, HttpClient? client = null) => GetBody(client ?? Client, Url + query);

    private static async Task<JsonNode> GetBody(HttpClient client, string url)
    {
        var r = await client.GetAsync(url);
        Assert.Equal(200, (int)r.StatusCode);
        return await Body(r);
    }

    private static string Names(JsonNode page) =>
        string.Join(",", page["items"]!.AsArray().Select(b => (string?)b!["name"]));

    // One battery per status rule; each slot is (started, submitted).
    private async Task<(BatteryType Intake, BatteryType Exit)> SeedBatteries()
    {
        var slot = await Seed(NewType("Slot"));
        var intake = await Seed(new BatteryType { Title = "Intake", FormTypeIds = [slot.Id, slot.Id] });
        var exit = await Seed(new BatteryType { Title = "exit" });
        await Add(intake, "untouched", (false, false), (false, false));
        await Add(intake, "Started", (true, false), (false, false));
        await Add(intake, "half", (true, true), (false, false));
        await Add(intake, "Done", (true, true), (false, true));
        await Add(exit, "empty");
        return (intake, exit);

        async Task Add(BatteryType type, string name, params (bool Started, bool Submitted)[] slots) =>
            await Seed(new Battery
            {
                BatteryTypeId = type.Id,
                Name = name,
                Forms = [.. slots.Select((s, i) => new Form
                {
                    FormTypeId = slot.Id, BatteryOrder = i,
                    StartedAt = s.Started ? Time : null, SubmittedAt = s.Submitted ? Time : null,
                })],
            });
    }

    [Theory]
    [InlineData("", "empty,Done,half,Started,untouched")]
    [InlineData("sort=createdAt", "untouched,Started,half,Done,empty")]
    [InlineData("sort=updatedAt", "untouched,Started,half,Done,empty")]
    [InlineData("sort=-updatedAt", "empty,Done,half,Started,untouched")]
    [InlineData("sort=name", "Done,empty,half,Started,untouched")]
    [InlineData("sort=-name", "untouched,Started,half,empty,Done")]
    [InlineData("sort=typeTitle", "empty,Done,half,Started,untouched")]
    [InlineData("sort=-typeTitle", "Done,half,Started,untouched,empty")]
    // The same rules as batteryStatus in the frontend.
    [InlineData("status=pending", "empty,untouched")]
    [InlineData("status=in_progress", "half,Started")]
    [InlineData("status=submitted", "Done")]
    [InlineData("search=HAL", "half")]
    [InlineData("search=exit", "empty")]
    [InlineData("search=%25", "")]
    public async Task Sorts_and_filters(string query, string expected)
    {
        await SeedBatteries();

        var page = await Get($"?{query}");

        Assert.Equal(expected, Names(page));
        Assert.Equal(page["items"]!.AsArray().Count, (int)page["total"]!);
    }

    // The query joins the slots. Limiting the joined rows would cut a battery's slots or
    // return too few batteries.
    [Fact]
    public async Task Pages_count_batteries_and_keep_every_slot()
    {
        var (intake, _) = await SeedBatteries();

        var page = await Get($"?batteryTypeId={intake.Id}&pageSize=3&page=1");

        Assert.Equal("Done,half,Started", Names(page));
        Assert.Equal(4, (int)page["total"]!);
        Assert.All(page["items"]!.AsArray(), b => Assert.Equal([0, 1], b!["forms"]!.AsArray().Select(s => (int)s!["order"]!)));
        Assert.Equal("untouched", Names(await Get($"?batteryTypeId={intake.Id}&pageSize=3&page=2")));
    }

    [Fact]
    public async Task A_bad_value_is_a_validation_problem()
    {
        var errors = await Errors(await Client.GetAsync($"{Url}?sort=submittedAt&status=complete&pageSize=101"));

        Assert.Equal("Sort by one of: createdAt, updatedAt, name, typeTitle. Put \"-\" in front for descending order.", (string?)errors["sort"]![0]);
        Assert.Equal("Status is one of: pending, in_progress, submitted.", (string?)errors["status"]![0]);
        Assert.Equal("The field PageSize must be between 1 and 100.", (string?)errors["pageSize"]![0]);
    }

    [Fact]
    public async Task A_visitor_gets_no_tokens_and_an_owner_only_their_own()
    {
        await SeedBatteries();
        var other = await SignedInClient("other@example.com");

        var visitor = await GetBody(Anonymous, $"{Public}/batteries?status=submitted");

        Assert.Equal("Done", Names(visitor));
        Assert.Equal(Guid.Empty, (Guid)visitor["items"]![0]!["shareToken"]!);
        Assert.All(visitor["items"]![0]!["forms"]!.AsArray(), s => Assert.Equal(Guid.Empty, (Guid)s!["shareToken"]!));
        Assert.Equal(0, (int)(await Get("?search=intake", other))["total"]!);
    }
}
