using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Data;

namespace FormBuilder.Tests;

// Two users of one tenant have the same rights on every row. OwnershipTests covers the
// other side: a user of another tenant.
public class TenantTests(PostgresFixture fx) : ApiTest(fx)
{
    private static async Task<JsonNode> Created(Task<HttpResponseMessage> response)
    {
        var r = await response;
        Assert.Equal(201, (int)r.StatusCode);
        return await Body(r);
    }

    private static async Task Answers(int status, Task<HttpResponseMessage> response) =>
        Assert.Equal(status, (int)(await response).StatusCode);

    [Fact]
    public async Task A_colleague_edits_and_deletes_the_types_of_the_first_user()
    {
        var colleague = await ColleagueClient();
        var type = await Created(Client.PostAsJsonAsync("/api/form-types", new { title = "First" }));
        var batteryType = await Created(Client.PostAsJsonAsync("/api/battery-types", new { title = "First", formTypeIds = new[] { (Guid)type["id"]! } }));
        var (typeUrl, batteryTypeUrl) = ($"/api/form-types/{type["id"]}", $"/api/battery-types/{batteryType["id"]}");

        Assert.Single(await Rows(await colleague.GetAsync("/api/form-types")));
        Assert.Single(await Rows(await colleague.GetAsync("/api/battery-types")));
        await Answers(200, colleague.PatchAsJsonAsync(typeUrl, new { title = "Changed", formJson = new { title = "New" } }));
        await Answers(200, colleague.PatchAsJsonAsync(batteryTypeUrl, new { title = "Changed" }));

        var seen = await Body(await Client.GetAsync(typeUrl));
        Assert.Equal(("Changed", "New"), ((string?)seen["title"], (string?)seen["formJson"]!["title"]));
        Assert.Equal("Changed", (string?)(await Body(await Client.GetAsync(batteryTypeUrl)))["title"]);

        await Answers(204, colleague.DeleteAsync(batteryTypeUrl));
        await Answers(204, colleague.DeleteAsync(typeUrl));
        await Answers(404, Client.GetAsync(typeUrl));
    }

    [Fact]
    public async Task The_first_user_sees_what_a_colleague_creates_from_their_types()
    {
        var colleague = await ColleagueClient();
        var type = await Seed(NewType("First"));

        var own = await Created(colleague.PostAsJsonAsync("/api/form-types", new { title = "Second" }));
        var batteryType = await Created(colleague.PostAsJsonAsync("/api/battery-types", new { title = "Both", formTypeIds = new[] { type.Id, (Guid)own["id"]! } }));
        var form = await Created(colleague.PostAsJsonAsync("/api/forms", new { formTypeId = type.Id }));
        var battery = await Created(colleague.PostAsJsonAsync("/api/batteries", new { batteryTypeId = (Guid)batteryType["id"]! }));

        foreach (var url in new[] { $"/api/form-types/{own["id"]}", $"/api/battery-types/{batteryType["id"]}", $"/api/forms/{form["id"]}", $"/api/batteries/{battery["id"]}" })
            await Answers(200, Client.GetAsync(url));
        await using var db = Db();
        Assert.True(await db.FormTypes.AllAsync(x => x.TenantId == PostgresFixture.TenantId));
        Assert.True(await db.BatteryTypes.AllAsync(x => x.TenantId == PostgresFixture.TenantId));
    }

    [Fact]
    public async Task A_colleague_reads_the_submitted_answers_everywhere_the_first_user_can()
    {
        var colleague = await ColleagueClient();
        var type = await Seed(NewType());
        var form = await Seed(new Form { FormTypeId = type.Id, Name = "Shared" });
        var events = new { commands = new object[] {
            new { seq = 0, command = "StartForm", at = DateTimeOffset.UtcNow, payload = new { } },
            new { seq = 1, command = "ChangeAnswer", at = DateTimeOffset.UtcNow, payload = new { name = "q1", value = "secret" } } } };
        await Answers(204, Anonymous.PostAsJsonAsync($"{Public}/forms/by-token/{form.ShareToken}/commands", events));
        await Answers(200, Anonymous.PatchAsJsonAsync($"{Public}/forms/by-token/{form.ShareToken}/submit", new { answers = new { q1 = "secret" } }));

        // Results, replay, activity, lists and the share link hold the same for both.
        foreach (var url in new[]
                 {
                     $"/api/forms/{form.Id}", $"/api/forms/{form.Id}/commands", "/api/forms/activity", "/api/forms",
                     $"{Public}/forms/by-token/{form.ShareToken}",
                 })
        {
            var (first, second) = (await Client.GetAsync(url), await colleague.GetAsync(url));
            Assert.Equal((200, 200), ((int)first.StatusCode, (int)second.StatusCode));
            var text = await second.Content.ReadAsStringAsync();
            Assert.Contains("secret", text);
            Assert.Equal(await first.Content.ReadAsStringAsync(), text);
        }
        await Answers(200, colleague.GetAsync($"/api/forms/{form.Id}/pdf"));
    }

    [Fact]
    public async Task The_tenant_shows_its_own_users_and_a_rename_reaches_all_of_them()
    {
        var colleague = await ColleagueClient();
        var other = await SignedInClient("other@example.com");

        var renamed = await Client.PatchAsJsonAsync("/api/auth/tenant", new { name = " Acme " });

        Assert.Equal(200, (int)renamed.StatusCode);
        await using var auth = AuthDb();
        var ids = await auth.Users.ToDictionaryAsync(u => u.Email!, u => u.Id);
        var expected = $$"""
            {"name": "Acme", "users": [
                {"id": "{{ids[ColleagueEmail]}}", "email": "{{ColleagueEmail}}"},
                {"id": "{{ids[PostgresFixture.OwnerEmail]}}", "email": "{{PostgresFixture.OwnerEmail}}"}]}
            """;
        Assert.True(JsonEquals(await Body(renamed), expected));
        Assert.True(JsonEquals(await Body(await colleague.GetAsync("/api/auth/tenant")), expected));
        Assert.Equal("Acme", (string?)(await Body(await colleague.GetAsync("/api/auth/me")))["tenantName"]);
        Assert.True(JsonEquals(await Body(await other.GetAsync("/api/auth/tenant")),
            $$"""{"name": "other@example.com", "users": [{"id": "{{ids["other@example.com"]}}", "email": "other@example.com"}]}"""));
    }

    [Theory]
    [InlineData("  ", "The Name field is required.")]
    [InlineData(null, "The Name field is required.")]
    [InlineData("long", "The field Name must be a string or array type with a maximum length of '256'.")]
    public async Task A_tenant_name_must_not_be_blank_or_too_long(string? name, string message)
    {
        var errors = await Errors(await Client.PatchAsJsonAsync("/api/auth/tenant", new { name = name == "long" ? new string('x', 257) : name }));

        Assert.Equal(message, (string?)errors["name"]![0]);
    }

    [Fact]
    public async Task Create_user_needs_a_colleague_who_exists()
    {
        var output = new StringWriter();

        var code = await AuthApi.Cli.RunAsync(["create-user", ColleagueEmail, "nobody@example.com"], Fx.Hosts.Auth.Services, new StringReader(Password), output);

        Assert.Equal(1, code);
        Assert.Equal("No user has the email nobody@example.com, so colleague@example.com has no tenant to join.", output.ToString().Trim());
        await using var db = AuthDb();
        Assert.False(await db.Users.AnyAsync(x => x.Email == ColleagueEmail));
        Assert.Equal(1, await db.Tenants.CountAsync());
    }
}
