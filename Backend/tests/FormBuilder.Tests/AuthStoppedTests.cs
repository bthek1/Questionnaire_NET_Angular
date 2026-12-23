using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using FormBuilder.FormApi.Data;

namespace FormBuilder.Tests;

// What still works while AuthApi is stopped (issue #23). FormApi checks tokens with the keys it
// loaded before, so it needs AuthApi only to load them once. The email of a submit waits in the
// queue: OwnerEmailTests.A_submit_while_AuthApi_is_stopped_is_emailed_when_it_is_back.
public class AuthStoppedTests(PostgresFixture fx) : ApiTest(fx)
{
    // An access token of the fixture owner, from the running AuthApi.
    private async Task<string> AccessCookie()
    {
        using var client = Fx.Hosts.CreateClient(new() { HandleCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/token");
        request.Headers.Add("Cookie", Fx.OwnerCookie);
        var r = await client.SendAsync(request);
        r.EnsureSuccessStatusCode();
        return r.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(AccessToken.Cookie + "=")).Split(';')[0];
    }

    private static HttpClient WithCookie(ApiHosts hosts, string cookie)
    {
        var client = hosts.CreateClient(new() { HandleCookies = false });
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        return client;
    }

    [Fact]
    public async Task A_visitor_opens_fills_in_and_submits_a_form()
    {
        await using var hosts = Fx.Hosts.WithForm(_ => { });
        hosts.AuthStopped = true;
        var form = await Seed(new Form { FormTypeId = (await Seed(NewType())).Id });
        var visitor = hosts.CreateClient();
        var url = $"{Public}/forms/by-token/{form.ShareToken}";

        Assert.Equal(200, (int)(await visitor.GetAsync($"{Public}/forms")).StatusCode);
        Assert.Equal(200, (int)(await visitor.GetAsync(url)).StatusCode);
        var events = new object[]
        {
            new { seq = 0, command = "StartForm", at = "2026-01-01T00:00:00Z", payload = new { data = new { }, pageNo = 0, formHash = "abc" } },
            new { seq = 1, command = "ChangeAnswer", at = "2026-01-01T00:00:01Z", payload = new { name = "q1", value = "Ada" } },
        };
        Assert.Equal(204, (int)(await visitor.PostAsJsonAsync($"{url}/commands", new { commands = events })).StatusCode);
        Assert.Equal(200, (int)(await visitor.PatchAsJsonAsync($"{url}/submit", new { answers = new { q1 = "Ada" } })).StatusCode);

        await using var db = Db();
        Assert.NotNull((await db.Forms.FindAsync(form.Id))!.SubmittedAt);
    }

    [Fact]
    public async Task An_owner_works_until_the_token_expires_and_is_then_refused_not_made_a_visitor()
    {
        var time = new MovableTime(DateTimeOffset.UtcNow);
        await using var hosts = Fx.Hosts.WithForm(b => b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(time)));
        var owner = WithCookie(hosts, await AccessCookie());
        Assert.Equal(200, (int)(await owner.GetAsync("/api/form-types")).StatusCode);

        hosts.AuthStopped = true;

        // The renewal fails (a proxy answers 502), and the app keeps the session and shows the error.
        await Assert.ThrowsAsync<HttpRequestException>(() => owner.PostAsync("/api/auth/token", null));
        Assert.Equal(200, (int)(await owner.GetAsync("/api/form-types")).StatusCode);

        time.Now += AccessToken.Lifetime;
        var expired = await owner.GetAsync("/api/form-types");
        await AssertProblem(expired, 401, "Your session has expired. Sign in again.");
        Assert.Equal(AccessToken.ExpiredType, (string?)(await Body(expired))["type"]);
    }

    [Fact]
    public async Task A_FormApi_started_without_AuthApi_serves_visitors_and_answers_503_to_owners_until_it_has_the_keys()
    {
        var cookie = await AccessCookie();
        await using var hosts = Fx.Hosts.WithForm(_ => { });
        hosts.AuthStopped = true;
        var owner = WithCookie(hosts, cookie);

        Assert.Equal(200, (int)(await hosts.CreateClient().GetAsync($"{Public}/forms")).StatusCode);
        await AssertProblem(await owner.GetAsync("/api/form-types"), 503, "Sign-in cannot be checked right now. Try again in a minute.");
        await AssertProblem(await owner.GetAsync($"{Public}/forms"), 503, "Sign-in cannot be checked right now. Try again in a minute.");

        hosts.AuthStopped = false;

        Assert.Equal(200, (int)(await owner.GetAsync("/api/form-types")).StatusCode);
    }
}
