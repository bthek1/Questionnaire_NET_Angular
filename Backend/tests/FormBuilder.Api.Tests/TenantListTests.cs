using System.Text.Json.Nodes;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

// GET /api/tenants. Answers without a session are cached, so most tests ask with one.
public class TenantListTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string Url = "/api/tenants";

    private async Task<JsonArray> List()
    {
        var r = await Client.GetAsync(Url);
        Assert.Equal(200, (int)r.StatusCode);
        return (await Body(r)).AsArray();
    }

    // A host of its own has an empty cache.
    private HttpClient Visitor() => Fx.Factory.WithWebHostBuilder(_ => { }).CreateClient();

    private async Task<Guid> AddTenant(DateTime? provisionedAt = null)
    {
        var tenant = new Tenant { Id = Guid.CreateVersion7(), Name = "Secret name", ProvisionedAt = provisionedAt };
        await using var db = Catalog();
        db.Add(tenant);
        await db.SaveChangesAsync();
        return tenant.Id;
    }

    private async Task SeedForm(Guid tenant, bool isPublic = true)
    {
        var type = NewType();
        type.TenantId = tenant;
        type.IsPublic = isPublic;
        await using var db = Db(tenant);
        db.AddRange(type, new Form { FormTypeId = type.Id });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_visitor_sees_the_id_and_the_public_counts_but_never_a_name()
    {
        var type = await Seed(NewType());
        var batteryType = await Seed(new BatteryType { Title = "Intake", FormTypeIds = [type.Id] });
        var battery = await Seed(new Battery { BatteryTypeId = batteryType.Id, Name = "B" });
        await Seed(new Form { FormTypeId = type.Id, BatteryId = battery.Id, BatteryOrder = 0 });
        await Seed(new Form { FormTypeId = type.Id });
        await SeedForm(PostgresFixture.TenantId, isPublic: false);
        var other = await AddTenant();
        await Fx.ProvisionAsync(other);
        await SeedForm(other);

        Assert.Equal(
            $$"""[{"id":"{{PostgresFixture.TenantId}}","forms":2,"batteries":1},{"id":"{{other}}","forms":1,"batteries":0}]""",
            await Visitor().GetStringAsync(Url));
    }

    [Fact]
    public async Task A_tenant_without_a_public_form_is_not_listed()
    {
        await Seed(NewType());
        var privateOnly = await AddTenant();
        await Fx.ProvisionAsync(privateOnly);
        await SeedForm(privateOnly, isPublic: false);

        Assert.Empty(await List());
    }

    [Fact]
    public async Task A_tenant_whose_database_is_gone_does_not_hide_the_others()
    {
        await AddTenant(provisionedAt: DateTime.UtcNow);
        await SeedForm(PostgresFixture.TenantId);

        Assert.Equal(PostgresFixture.TenantId, (Guid)Assert.Single(await List())!["id"]!);
    }

    [Fact]
    public async Task A_visitor_cannot_get_past_the_cache()
    {
        var visitor = Visitor();
        Assert.Equal("[]", await visitor.GetStringAsync(Url));
        await SeedForm(PostgresFixture.TenantId);

        Assert.Equal("[]", await visitor.GetStringAsync($"{Url}?x=1"));
        Assert.Single(await List());
    }
}
