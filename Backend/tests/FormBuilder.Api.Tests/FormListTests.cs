using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

// Paging, order and filters of GET /api/forms, for the owner and for a visitor.
public class FormListTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string Url = "/api/forms";
    private static readonly DateTime Time = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private Task<JsonNode> Get(string query, HttpClient? client = null) => GetBody(client ?? Client, Url + query);

    private static async Task<JsonNode> GetBody(HttpClient client, string url)
    {
        var r = await client.GetAsync(url);
        Assert.Equal(200, (int)r.StatusCode);
        return await Body(r);
    }

    private static string Names(JsonNode page) =>
        string.Join(",", page["items"]!.AsArray().Select(f => (string?)f!["name"]));

    private static (int Total, int Page, int PageSize) Meta(JsonNode page) =>
        ((int)page["total"]!, (int)page["page"]!, (int)page["pageSize"]!);

    // Seeded oldest first. Rows with equal sort keys are listed newest first.
    private async Task<(FormType Mood, FormType Sleep)> SeedForms()
    {
        var mood = await Seed(NewType("Mood"));
        var sleep = await Seed(NewType("sleep 100%"));
        await Seed(new Form { FormTypeId = sleep.Id, Name = "beta" });
        await Seed(new Form { FormTypeId = mood.Id, Name = "Delta", StartedAt = Time });
        await Seed(new Form { FormTypeId = sleep.Id, Name = "alpha", StartedAt = Time, SubmittedAt = Time.AddDays(2) });
        await Seed(new Form { FormTypeId = mood.Id, Name = "Charlie", SubmittedAt = Time.AddDays(1), IsPublic = true });
        return (mood, sleep);
    }

    [Fact]
    public async Task The_default_is_the_first_25_newest_first()
    {
        var type = await Seed(NewType());
        for (var i = 1; i <= 27; i++) await Seed(new Form { FormTypeId = type.Id, Name = $"{i}" });

        var first = await Get("");
        var second = await Get("?page=2");

        Assert.Equal((27, 1, 25), Meta(first));
        Assert.Equal(string.Join(",", Enumerable.Range(3, 25).Reverse()), Names(first));
        Assert.Equal((27, 2, 25), Meta(second));
        Assert.Equal("2,1", Names(second));
    }

    [Fact]
    public async Task A_page_past_the_end_is_empty_with_the_real_total()
    {
        await SeedForms();

        var page = await Get("?page=9&pageSize=2");

        Assert.Equal((4, 9, 2), Meta(page));
        Assert.Empty(page["items"]!.AsArray());
    }

    // The database may return rows with equal sort keys in any order, so without the id as
    // the last key a row could be on two pages and another on none.
    [Theory]
    [InlineData("name")]
    [InlineData("-typeTitle")]
    [InlineData("submittedAt")]
    public async Task Rows_with_equal_sort_keys_appear_once_across_the_pages(string sort)
    {
        var type = await Seed(NewType());
        var ids = new List<Guid>();
        for (var i = 0; i < 11; i++) ids.Add((await Seed(new Form { FormTypeId = type.Id, Name = "same" })).Id);

        var seen = new List<Guid>();
        for (var page = 1; page <= 4; page++)
            seen.AddRange((await Get($"?sort={sort}&pageSize=3&page={page}"))["items"]!.AsArray().Select(f => (Guid)f!["id"]!));

        Assert.Equal(ids.Order(), seen.Order());
    }

    [Theory]
    [InlineData("createdAt", "beta,Delta,alpha,Charlie")]
    [InlineData("-createdAt", "Charlie,alpha,Delta,beta")]
    [InlineData("updatedAt", "beta,Delta,alpha,Charlie")]
    [InlineData("-updatedAt", "Charlie,alpha,Delta,beta")]
    [InlineData("name", "alpha,beta,Charlie,Delta")]
    [InlineData("-name", "Delta,Charlie,beta,alpha")]
    [InlineData("typeTitle", "Charlie,Delta,alpha,beta")]
    [InlineData("-typeTitle", "alpha,beta,Charlie,Delta")]
    // The two forms without a submit time stay last.
    [InlineData("submittedAt", "Charlie,alpha,Delta,beta")]
    [InlineData("-submittedAt", "alpha,Charlie,Delta,beta")]
    public async Task Sorts_by_each_field_in_both_directions(string sort, string expected)
    {
        await SeedForms();

        Assert.Equal(expected, Names(await Get($"?sort={sort}")));
    }

    [Theory]
    [InlineData("status=pending", "beta")]
    [InlineData("status=in_progress", "Delta")]
    [InlineData("status=submitted", "alpha,Charlie")]
    [InlineData("isPublic=true", "Charlie")]
    [InlineData("isPublic=false", "alpha,beta,Delta")]
    [InlineData("search=ALPHA", "alpha")]
    [InlineData("search=%20elt%20", "Delta")]
    [InlineData("search=mood", "Charlie,Delta")]
    [InlineData("search=%20", "alpha,beta,Charlie,Delta")]
    [InlineData("search=nothing", "")]
    // Wildcards and the escape character are plain text.
    [InlineData("search=100%25", "alpha,beta")]
    [InlineData("search=%25eep", "")]
    [InlineData("search=_", "")]
    [InlineData("search=%5C", "")]
    [InlineData("search=mood&status=submitted", "Charlie")]
    public async Task Filters(string filter, string expected)
    {
        await SeedForms();

        var page = await Get($"?sort=name&{filter}");

        Assert.Equal(expected, Names(page));
        Assert.Equal(page["items"]!.AsArray().Count, (int)page["total"]!);
    }

    [Fact]
    public async Task Filters_by_form_type_and_counts_the_matches_beyond_the_page()
    {
        var (mood, _) = await SeedForms();

        var page = await Get($"?formTypeId={mood.Id}&pageSize=1");

        Assert.Equal("Charlie", Names(page));
        Assert.Equal((2, 1, 1), Meta(page));
    }

    [Theory]
    [InlineData("page=0", "page", "The field Page must be between 1 and 1000000.")]
    [InlineData("pageSize=0", "pageSize", "The field PageSize must be between 1 and 100.")]
    [InlineData("pageSize=101", "pageSize", "The field PageSize must be between 1 and 100.")]
    [InlineData("status=done", "status", "Status is one of: pending, in_progress, submitted.")]
    [InlineData("sort=shareToken", "sort", "Sort by one of: createdAt, updatedAt, submittedAt, name, typeTitle. Put \"-\" in front for descending order.")]
    public async Task A_bad_value_is_a_validation_problem(string query, string field, string message)
    {
        Assert.Equal(message, (string?)(await Errors(await Client.GetAsync($"{Url}?{query}")))[field]![0]);
    }

    [Fact]
    public async Task A_visitor_filters_every_owners_forms_without_tokens_or_answers()
    {
        var (mood, _) = await SeedForms();
        await Seed(new Form { FormTypeId = mood.Id, Name = "Echo", SubmittedAt = Time, AnswersJson = """{"q1": "secret answer"}""" });

        var page = await Get($"?formTypeId={mood.Id}&status=submitted&sort=name", Anonymous);

        Assert.Equal("Charlie,Echo", Names(page));
        Assert.All(page["items"]!.AsArray(), f => Assert.Equal(Guid.Empty, (Guid)f!["shareToken"]!));
        Assert.DoesNotContain("secret answer", page.ToJsonString());
        // Answers are not searchable: a visitor could otherwise guess them word by word.
        Assert.Equal(0, (int)(await Get("?search=secret", Anonymous))["total"]!);
    }

    [Fact]
    public async Task Rows_of_another_owner_or_of_none_are_never_counted()
    {
        var (mood, _) = await SeedForms();
        var other = await SignedInClient("other@example.com");
        var theirs = await Body(await other.PostAsJsonAsync("/api/form-types", new { title = "Mood" }));
        await other.PostAsJsonAsync(Url, new { formTypeId = (Guid)theirs["id"]!, name = "Theirs" });
        await using (var db = Db())
        {
            db.Add(new Form { FormType = NewType("Mood"), Name = "Nobody's" });
            await db.SaveChangesAsync();
        }

        Assert.Equal(2, (int)(await Get("?search=mood"))["total"]!);
        Assert.Equal(1, (int)(await Get("?search=mood", other))["total"]!);
        Assert.Equal(0, (int)(await Get($"?formTypeId={mood.Id}", other))["total"]!);
        Assert.Equal(3, (int)(await Get("?search=mood", Anonymous))["total"]!);
    }

    [Fact]
    public async Task Counts_every_own_type_newest_first()
    {
        await SeedForms();
        await Seed(NewType("Unused"));
        var other = await SignedInClient("other@example.com");

        var counts = (await GetBody(Client, $"{Url}/counts")).AsArray();

        Assert.Equal([("Unused", 0), ("sleep 100%", 2), ("Mood", 2)], counts.Select(c => ((string)c!["title"]!, (int)c["count"]!)));
        Assert.Equal("[]", (await GetBody(other, $"{Url}/counts")).ToJsonString());
    }
}
