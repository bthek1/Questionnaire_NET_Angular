using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

// Paging, order and search of GET /api/form-types and /api/battery-types, which share one
// query type. FormListTests covers the shared rules.
public class TypeListTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string FormTypes = "/api/form-types";
    private const string BatteryTypes = "/api/battery-types";

    private async Task<(string Titles, int Total)> Get(string url, HttpClient? client = null)
    {
        var r = await (client ?? Client).GetAsync(url);
        Assert.Equal(200, (int)r.StatusCode);
        var page = await Body(r);
        return (string.Join(",", page["items"]!.AsArray().Select(t => (string?)t!["title"])), (int)page["total"]!);
    }

    // The last one created is the first one changed afterwards.
    private async Task SeedTypes()
    {
        foreach (var title in new[] { "beta", "Alpha", "gamma 50%" })
        {
            await Seed(NewType(title));
            await Seed(new BatteryType { Title = title });
        }
        await using var db = Db();
        db.FormTypes.Single(t => t.Title == "beta").FormJson = "{}";
        db.BatteryTypes.Single(t => t.Title == "beta").Description = "changed";
        await db.SaveChangesAsync();
    }

    [Theory]
    [InlineData("", "gamma 50%,Alpha,beta", 3)]
    [InlineData("?sort=createdAt", "beta,Alpha,gamma 50%", 3)]
    [InlineData("?sort=-updatedAt", "beta,gamma 50%,Alpha", 3)]
    [InlineData("?sort=updatedAt", "Alpha,gamma 50%,beta", 3)]
    [InlineData("?sort=title", "Alpha,beta,gamma 50%", 3)]
    [InlineData("?sort=-title", "gamma 50%,beta,Alpha", 3)]
    [InlineData("?search=ALP", "Alpha", 1)]
    [InlineData("?search=50%25", "gamma 50%", 1)]
    [InlineData("?sort=title&pageSize=2&page=2", "gamma 50%", 3)]
    public async Task Sorts_searches_and_pages(string query, string titles, int total)
    {
        await SeedTypes();

        Assert.Equal((titles, total), await Get(FormTypes + query));
        Assert.Equal((titles, total), await Get(BatteryTypes + query));
    }

    [Fact]
    public async Task Only_the_owner_gets_rows_and_bad_values_are_refused()
    {
        await SeedTypes();
        var other = await SignedInClient("other@example.com");

        foreach (var url in new[] { FormTypes, BatteryTypes })
        {
            Assert.Equal(("", 0), await Get(url + "?search=alpha", other));
            Assert.Equal(401, (int)(await Anonymous.GetAsync(url)).StatusCode);
            var errors = await Errors(await Client.GetAsync(url + "?sort=name"));
            Assert.Equal("Sort by one of: createdAt, updatedAt, title. Put \"-\" in front for descending order.", (string?)errors["sort"]![0]);
        }
    }
}
