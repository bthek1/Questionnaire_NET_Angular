using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

// The tenant in a public URL says where to look and grants nothing. A share token works only
// under its own tenant.
public class TenantUrlTests(PostgresFixture fx) : ApiTest(fx)
{
    private async Task<(Form Form, Battery Battery)> SeedRows(bool isPublic = true)
    {
        var type = NewType();
        type.IsPublic = isPublic;
        await Seed(type);
        // CreatedByVisitor, so that only the tenant can refuse the rename.
        var form = await Seed(new Form { FormTypeId = type.Id, Name = "Own", CreatedByVisitor = true });
        var batteryType = await Seed(new BatteryType { Title = "Intake", FormTypeIds = [type.Id] });
        var battery = await Seed(new Battery { BatteryTypeId = batteryType.Id, Name = "Own" });
        await Seed(new Form { FormTypeId = type.Id, BatteryId = battery.Id, BatteryOrder = 0, CreatedByVisitor = true });
        // Phase 5 of issue #22 copies these from the one database.
        if (PostgresFixture.Split)
        {
            await using var catalog = Catalog();
            catalog.AddRange(
                new OldShareLink { Token = form.ShareToken, TenantId = PostgresFixture.TenantId, Kind = OldShareLink.Form },
                new OldShareLink { Token = battery.ShareToken, TenantId = PostgresFixture.TenantId, Kind = OldShareLink.Battery });
            await catalog.SaveChangesAsync();
        }
        return (form, battery);
    }

    [Fact]
    public async Task Every_share_token_endpoint_answers_404_under_another_tenant()
    {
        var (form, battery) = await SeedRows();
        var (other, theirPage) = await OtherTenant();
        var events = new { events = new[] { new { seq = 0, type = "started", at = "2026-01-02T03:04:05Z", payload = new { answers = new { } } } } };
        (HttpMethod Method, string Path, object? Body)[] calls =
        [
            (HttpMethod.Get, $"/forms/by-token/{form.ShareToken}", null),
            (HttpMethod.Get, $"/forms/by-token/{form.ShareToken}/prior-answers", null),
            (HttpMethod.Get, $"/forms/by-token/{form.ShareToken}/events", null),
            (HttpMethod.Get, $"/forms/by-token/{form.ShareToken}/events/stream", null),
            (HttpMethod.Get, $"/batteries/by-token/{battery.ShareToken}", null),
            (HttpMethod.Post, $"/forms/by-token/{form.ShareToken}/events", events),
            (HttpMethod.Patch, $"/forms/by-token/{form.ShareToken}", new { name = "Own" }),
            (HttpMethod.Patch, $"/batteries/by-token/{battery.ShareToken}", new { name = "Own" }),
            (HttpMethod.Patch, $"/forms/by-token/{form.ShareToken}/submit", new { answers = new { } }),
        ];
        async Task<int> Send(HttpClient client, string page, (HttpMethod Method, string Path, object? Body) call)
        {
            using var r = await client.SendAsync(
                new HttpRequestMessage(call.Method, page + call.Path) { Content = call.Body is null ? null : JsonContent.Create(call.Body) },
                HttpCompletionOption.ResponseHeadersRead);
            return (int)r.StatusCode;
        }

        // The owner too: their own session must not make up for the wrong tenant.
        foreach (var client in new[] { Anonymous, Client, other })
        foreach (var call in calls)
            Assert.True(await Send(client, theirPage, call) == 404, $"{call.Method} {call.Path}");

        await using (var db = Db())
        {
            Assert.Equal(0, await db.RespondentEvents.CountAsync());
            Assert.False(await db.Forms.AnyAsync(x => x.SubmittedAt != null));
        }
        // The same calls work under the right tenant, so the 404 came from the URL.
        foreach (var call in calls)
            Assert.True(await Send(Anonymous, Public, call) is 200 or 204, $"{call.Method} {call.Path}");
    }

    [Fact]
    public async Task An_old_link_finds_the_tenant_of_its_form_or_battery()
    {
        var (form, battery) = await SeedRows();

        foreach (var token in new[] { form.ShareToken, battery.ShareToken })
            Assert.Equal($$"""{"tenantId":"{{PostgresFixture.TenantId}}"}""", await Anonymous.GetStringAsync($"/api/share-links/{token}"));
        await AssertProblem(await Anonymous.GetAsync($"/api/share-links/{Guid.NewGuid()}"), 404, "Share link not found.");
    }

    [Fact]
    public async Task An_old_link_to_something_private_works_only_for_the_tenant()
    {
        var (form, battery) = await SeedRows(isPublic: false);
        var (other, _) = await OtherTenant();

        foreach (var token in new[] { form.ShareToken, battery.ShareToken })
        {
            foreach (var client in new[] { Anonymous, other })
                await AssertProblem(await client.GetAsync($"/api/share-links/{token}"), 404, "Share link not found.");
            Assert.Equal(200, (int)(await Client.GetAsync($"/api/share-links/{token}")).StatusCode);
        }
    }

    [Fact]
    public void The_tenant_of_a_request_is_set_once()
    {
        var tenant = new CurrentTenant();
        Assert.Throws<InvalidOperationException>(() => tenant.Id);

        tenant.Set(PostgresFixture.TenantId);

        Assert.Equal(PostgresFixture.TenantId, tenant.Id);
        Assert.Throws<InvalidOperationException>(() => tenant.Set(Guid.NewGuid()));
    }
}
