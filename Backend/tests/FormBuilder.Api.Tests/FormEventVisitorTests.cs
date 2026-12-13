using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

// The anonymous signature (visitor_id) on every form event, and its cookie.
public class FormEventVisitorTests(PostgresFixture fx) : ApiTest(fx)
{
    private static readonly string[] RespondentTypes =
        ["started", "value_changed", "page_changed", "jumped", "completed", "opened", "closed"];

    // Each client keeps its own cookies, like a separate browser.
    private HttpClient Browser() => Fx.Factory.CreateClient();

    private async Task<FormType> PublicType() => await Seed(NewType());

    private static async Task<(Guid Id, Guid Token)> Create(HttpClient browser, Guid typeId, string page = Public)
    {
        var r = await browser.PostAsJsonAsync($"{page}/forms", new { formTypeId = typeId });
        Assert.Equal(201, (int)r.StatusCode);
        var body = await Body(r);
        return ((Guid)body["id"]!, (Guid)body["shareToken"]!);
    }

    private static async Task<HttpResponseMessage> Append(HttpClient browser, Guid token, params (int Seq, string Type)[] events) =>
        await AppendOn(Public, browser, token, events);

    private static async Task<HttpResponseMessage> AppendOn(string page, HttpClient browser, Guid token, params (int Seq, string Type)[] events)
    {
        var r = await browser.PostAsJsonAsync($"{page}/forms/by-token/{token}/events", new
        {
            events = events.Select(e => new { seq = e.Seq, type = e.Type, at = "2026-01-01T00:00:00Z", payload = new { } }),
        });
        Assert.Equal(204, (int)r.StatusCode);
        return r;
    }

    private static Task<HttpResponseMessage> Submit(HttpClient browser, Guid token) =>
        browser.PatchAsJsonAsync($"{Public}/forms/by-token/{token}/submit", new { answers = new { } });

    private async Task<List<FormEvent>> Events(Guid? formId = null)
    {
        await using var db = Db();
        return await db.FormEvents.Where(x => formId == null || x.FormId == formId).OrderBy(x => x.Id).ToListAsync();
    }

    private static string? VisitorCookie(HttpResponseMessage r) =>
        r.Headers.TryGetValues("Set-Cookie", out var all) ? all.SingleOrDefault(c => c.StartsWith("visitor=")) : null;

    [Fact]
    public async Task Every_event_type_gets_the_signature_of_its_browser()
    {
        var type = await PublicType();
        var browser = Browser();
        var (id, token) = await Create(browser, type.Id);
        await Append(browser, token, [.. RespondentTypes.Select((t, i) => (i, t))]);
        Assert.Equal(200, (int)(await Submit(browser, token)).StatusCode);

        var events = await Events(id);

        Assert.Equal(["created", .. RespondentTypes, "submitted"], events.Select(e => e.Type));
        Assert.NotNull(Assert.Single(events.Select(e => e.VisitorId).Distinct()));
    }

    [Fact]
    public async Task Every_way_to_create_a_form_is_signed()
    {
        var type = await PublicType();
        var batteryType = await Seed(new BatteryType { Title = "Battery", FormTypeIds = [type.Id, type.Id] });
        await Client.PostAsJsonAsync("/api/forms", new { formTypeId = type.Id });
        var browser = Browser();
        await browser.PostAsJsonAsync($"{Public}/forms", new { formTypeId = type.Id });
        await browser.PostAsJsonAsync($"{Public}/batteries", new { batteryTypeId = batteryType.Id });

        var ids = (await Events()).Select(e => e.VisitorId).ToList();

        // The owner's form, then the visitor's own form and two battery slots.
        Assert.Equal(4, ids.Count);
        Assert.DoesNotContain(null, ids);
        Assert.NotEqual(ids[0], ids[1]);
        Assert.Single(ids.Skip(1).Distinct());
    }

    [Fact]
    public async Task A_browser_keeps_its_signature_across_forms_and_another_browser_gets_its_own()
    {
        var type = await PublicType();
        var (first, second) = (Browser(), Browser());
        var (a, token) = await Create(first, type.Id);
        var (b, _) = await Create(first, type.Id);
        await Append(first, token, (0, "started"));
        await Append(second, token, (1, "opened"));
        await Submit(second, token);

        var signatures = (await Events(a)).Select(e => e.VisitorId).ToList();

        Assert.Equal(signatures[0], (await Events(b)).Single().VisitorId);
        Assert.Equal(signatures[0], signatures[1]);
        Assert.NotEqual(signatures[0], signatures[2]);
        Assert.Equal(signatures[2], signatures[3]);
    }

    [Fact]
    public async Task Signing_in_does_not_change_the_signature()
    {
        var type = await PublicType();
        var browser = Browser();
        var (a, token) = await Create(browser, type.Id);
        await Register(browser, "someone@example.com");
        await LogIn(browser, "someone@example.com");
        await Append(browser, token, (0, "started"));

        Assert.Single((await Events(a)).Select(e => e.VisitorId).Distinct());
    }

    [Fact]
    public async Task A_resent_event_keeps_its_first_signature()
    {
        var (id, token) = await Create(Browser(), (await PublicType()).Id);
        await Append(Browser(), token, (0, "started"));
        var before = (await Events(id)).Select(e => (e.Seq, e.VisitorId)).ToList();

        await Append(Browser(), token, (0, "started"));

        Assert.Equal(before, (await Events(id)).Select(e => (e.Seq, e.VisitorId)));
    }

    [Fact]
    public async Task The_cookie_is_set_once_and_only_by_a_write()
    {
        var type = await PublicType();
        var (_, other) = await Create(Browser(), type.Id);
        var browser = Browser();
        foreach (var url in new[] { "/api/forms", "/api/form-types/options", $"{Public}/forms/by-token/{other}", $"{Public}/forms/by-token/{other}/events" })
            Assert.Null(VisitorCookie(await browser.GetAsync(url)));

        var cookie = VisitorCookie(await Append(browser, other, (0, "started")))!;
        Assert.Null(VisitorCookie(await Append(browser, other, (1, "opened"))));

        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains($"max-age={180 * 24 * 60 * 60}", cookie);
        // Tests run in Development over plain http, where a secure cookie would be dropped.
        Assert.DoesNotContain("secure", cookie);
    }

    [Fact]
    public async Task The_cookie_is_secure_outside_development()
    {
        var type = await PublicType();
        using var host = Fx.Factory.WithWebHostBuilder(b => b.UseEnvironment("Production"));

        var r = await host.CreateClient().PostAsJsonAsync($"{Public}/forms", new { formTypeId = type.Id });

        Assert.Equal(201, (int)r.StatusCode);
        Assert.Contains("secure", VisitorCookie(r));
    }

    [Theory]
    [InlineData("not-a-uuid")]
    [InlineData("")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task An_invalid_cookie_is_replaced(string value)
    {
        var (_, token) = await Create(Browser(), (await PublicType()).Id);
        var browser = Fx.Factory.CreateClient(new() { HandleCookies = false });
        browser.DefaultRequestHeaders.Add("Cookie", $"visitor={value}");

        var cookie = VisitorCookie(await Append(browser, token, (0, "started")))!;

        var stored = (await Events()).Single(e => e.Seq == 0).VisitorId;
        Assert.NotEqual(Guid.Empty, stored);
        Assert.StartsWith($"visitor={stored};", cookie);
    }

    [Fact]
    public async Task No_response_contains_the_raw_id()
    {
        var type = await PublicType();
        var browser = Browser();
        var created = await browser.PostAsJsonAsync($"{Public}/forms", new { formTypeId = type.Id });
        var form = await Body(created);
        var (id, token) = ((Guid)form["id"]!, (Guid)form["shareToken"]!);
        await Append(browser, token, (0, "started"));
        var submitted = await Submit(browser, token);
        var raw = (await Events(id))[0].VisitorId!.Value;

        var bodies = new List<string> { form.ToJsonString(), await submitted.Content.ReadAsStringAsync() };
        foreach (var url in new[] { $"/api/forms/{id}", $"/api/forms/{id}/events", "/api/forms/activity", "/api/forms", $"{Public}/forms/by-token/{token}", $"{Public}/forms/by-token/{token}/events" })
        {
            var r = await Client.GetAsync(url);
            Assert.Equal(200, (int)r.StatusCode);
            bodies.Add(await r.Content.ReadAsStringAsync());
        }

        Assert.All(bodies, b => Assert.DoesNotContain(raw.ToString(), b));
    }

    // The visitor codes in an owner's copy of a log.
    private static async Task<List<string?>> Codes(HttpClient owner, Guid formId) =>
        [.. (await Body(await owner.GetAsync($"/api/forms/{formId}/events"))).AsArray().Select(e => (string?)e!["visitor"])];

    [Fact]
    public async Task The_owner_gets_one_code_per_browser_the_same_on_all_their_forms()
    {
        var type = await PublicType();
        var (first, second) = (Browser(), Browser());
        var (a, tokenA) = await Create(first, type.Id);
        var (b, tokenB) = await Create(first, type.Id);
        await Append(first, tokenA, (0, "started"));
        await Append(second, tokenA, (1, "opened"));
        await Append(first, tokenB, (0, "started"));

        var codes = await Codes(Client, a);

        Assert.All(codes, c => Assert.Matches("^[0-9a-f]{8}$", c));
        Assert.NotEqual(codes[0], codes[1]);
        Assert.Equal([codes[0]], await Codes(Client, b));
        var activity = (await Body(await Client.GetAsync("/api/forms/activity"))).AsArray().Single(g => (Guid)g!["formId"]! == a)!;
        Assert.Equal([codes[1], codes[0]], activity["events"]!.AsArray().Select(e => (string?)e!["visitor"]));
    }

    [Fact]
    public async Task Another_owner_gets_a_different_code_for_the_same_browser()
    {
        var (other, theirPage) = await OtherTenant();
        var created = await Body(await other.PostAsJsonAsync("/api/form-types", new { title = "Other", formJson = new { } }));
        var browser = Browser();
        var (mine, myToken) = await Create(browser, (await PublicType()).Id);
        var (theirs, theirToken) = await Create(browser, (Guid)created["id"]!, theirPage);
        await Append(browser, myToken, (0, "started"));
        await AppendOn(theirPage, browser, theirToken, (0, "started"));

        var (myCode, theirCode) = ((await Codes(Client, mine)).Single(), (await Codes(other, theirs)).Single());

        Assert.NotNull(myCode);
        Assert.NotNull(theirCode);
        Assert.NotEqual(myCode, theirCode);
    }

    private static async Task<List<(string? Code, bool Mine)>> Log(HttpClient browser, Guid token) =>
        [.. (await Body(await browser.GetAsync($"{Public}/forms/by-token/{token}/events"))).AsArray()
            .Select(e => ((string?)e!["visitor"], (bool)e["mine"]!))];

    [Fact]
    public async Task Respondents_see_who_changed_what_and_which_events_are_their_own()
    {
        var (first, second) = (Browser(), Browser());
        var (_, token) = await Create(first, (await PublicType()).Id);
        await Append(first, token, (0, "started"));
        await Append(second, token, (1, "opened"));

        var (one, two, stranger) = (await Log(first, token), await Log(second, token), await Log(Browser(), token));

        Assert.Equal([true, false], one.Select(e => e.Mine));
        Assert.Equal([false, true], two.Select(e => e.Mine));
        Assert.Equal([false, false], stranger.Select(e => e.Mine));
        Assert.Equal(one.Select(e => e.Code), two.Select(e => e.Code));
        Assert.NotEqual(one[0].Code, one[1].Code);
    }

    [Fact]
    public async Task A_respondent_cannot_follow_a_browser_across_forms_or_match_the_owners_codes()
    {
        var type = await PublicType();
        var browser = Browser();
        var (a, tokenA) = await Create(browser, type.Id);
        var (_, tokenB) = await Create(browser, type.Id);
        await Append(browser, tokenA, (0, "started"));
        await Append(browser, tokenB, (0, "started"));

        var codes = new[] { (await Log(browser, tokenA))[0].Code, (await Log(browser, tokenB))[0].Code, (await Codes(Client, a))[0] };

        Assert.All(codes, Assert.NotNull);
        Assert.Equal(3, codes.Distinct().Count());
    }

    [Fact]
    public async Task Old_events_have_no_code_and_are_nobodys()
    {
        var browser = Browser();
        var (id, token) = await Create(browser, (await PublicType()).Id);
        await Append(browser, token, (0, "started"));

        await using (var db = Db()) await db.FormEvents.ExecuteUpdateAsync(s => s.SetProperty(e => e.VisitorId, (Guid?)null));

        Assert.Equal([null], await Codes(Client, id));
        Assert.Equal([(null, false)], await Log(browser, token));
        // A browser without the cookie must not match a missing id.
        Assert.Equal([(null, false)], await Log(Browser(), token));
    }

    [Fact]
    public async Task Events_written_outside_a_request_have_no_signature()
    {
        var type = await PublicType();
        await Seed(new Form { FormTypeId = type.Id });
        Assert.Null(Assert.Single(await Events()).VisitorId);
    }
}
