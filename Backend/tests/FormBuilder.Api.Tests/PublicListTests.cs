using System.Text.Json.Nodes;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

// /api/public: what a visitor sees without a link, from the databases of all tenants.
public class PublicListTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string Forms = "/api/public/forms";
    private const string Batteries = "/api/public/batteries";
    private static readonly DateTime Time = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private async Task<Guid> OtherTenantId()
    {
        var tenant = new CatalogTenant { Id = Guid.CreateVersion7(), Name = "Secret name" };
        await using (var db = Catalog())
        {
            db.Add(tenant);
            await db.SaveChangesAsync();
        }
        await Fx.ProvisionAsync(tenant.Id);
        return tenant.Id;
    }

    private async Task<FormType> Type(Guid tenant, string title, bool isPublic = true)
    {
        var type = NewType(title);
        type.TenantId = tenant;
        type.IsPublic = isPublic;
        return await Seed(type);
    }

    private async Task Add(Guid tenant, params object[] rows)
    {
        await using var db = Db(tenant);
        // One at a time, so that each gets its own creation time.
        foreach (var row in rows)
        {
            db.Add(row);
            await db.SaveChangesAsync();
        }
    }

    private async Task<List<string>> Names(string url) =>
        [.. (await Rows(await Anonymous.GetAsync(url))).Select(x => (string)x!["name"]!)];

    [Fact]
    public async Task A_visitor_sees_the_public_forms_of_every_tenant_newest_first_without_answers()
    {
        var other = await OtherTenantId();
        var ours = await Type(PostgresFixture.TenantId, "Ours");
        var theirs = await Type(other, "Theirs");
        var hidden = await Type(other, "Hidden", isPublic: false);
        await Add(PostgresFixture.TenantId, new Form { FormTypeId = ours.Id, Name = "1" });
        await Add(other,
            new Form { FormTypeId = theirs.Id, Name = "2", AnswersJson = """{"q1": "secret"}""" },
            new Form { FormTypeId = hidden.Id, Name = "private" });
        await Add(PostgresFixture.TenantId, new Form { FormTypeId = ours.Id, Name = "3", SubmittedAt = Time, AnswersJson = """{"q1": "secret"}""", FormJsonSnapshot = """{"a": "secret"}""" });

        var body = await Body(await Anonymous.GetAsync(Forms));
        var rows = body["items"]!.AsArray();

        Assert.Equal(3, (int)body["total"]!);
        Assert.Equal(["3", "2", "1"], rows.Select(x => (string?)x!["name"]));
        Assert.Equal([PostgresFixture.TenantId, other, PostgresFixture.TenantId], rows.Select(x => (Guid)x!["tenantId"]!));
        Assert.Equal("Theirs", (string?)rows[1]!["formType"]!["title"]);
        Assert.Equal([true, false, false], rows.Select(x => (Guid)x!["shareToken"]! == Guid.Empty));
        Assert.DoesNotContain("ecret", body.ToJsonString());
        // The same row as on the page of its own tenant.
        var own = (await Rows(await Anonymous.GetAsync($"/api/tenants/{other}/forms"))).Single();
        Assert.True(JsonEquals(rows[1], own!.ToJsonString()));
    }

    [Fact]
    public async Task A_visitor_sees_the_public_batteries_of_every_tenant()
    {
        var other = await OtherTenantId();
        foreach (var tenant in new[] { PostgresFixture.TenantId, other })
        {
            var open = await Type(tenant, "Open");
            var closed = await Type(tenant, "Closed", isPublic: false);
            var type = new BatteryType { Title = "Intake", FormTypeIds = [open.Id], TenantId = tenant };
            var battery = new Battery { BatteryTypeId = type.Id, Name = "Seen" };
            var hidden = new Battery { BatteryTypeId = type.Id, Name = "Hidden" };
            await Add(tenant, type, battery, hidden,
                new Form { FormTypeId = open.Id, BatteryId = battery.Id, BatteryOrder = 1 },
                new Form { FormTypeId = open.Id, BatteryId = battery.Id, BatteryOrder = 0, StartedAt = Time },
                new Form { FormTypeId = closed.Id, BatteryId = hidden.Id, BatteryOrder = 0 });
        }

        var body = await Body(await Anonymous.GetAsync(Batteries));
        var rows = body["items"]!.AsArray();

        Assert.Equal(2, (int)body["total"]!);
        Assert.Equal([other, PostgresFixture.TenantId], rows.Select(x => (Guid)x!["tenantId"]!));
        var own = (await Rows(await Anonymous.GetAsync($"/api/tenants/{other}/batteries"))).Single();
        Assert.True(JsonEquals(rows[0], own!.ToJsonString()));
        Assert.Equal(2, rows[0]!["forms"]!.AsArray().Count);
        Assert.Equal(2, (await Names($"{Batteries}?status=in_progress&search=inta")).Count);
        Assert.Empty(await Names($"{Batteries}?status=submitted"));
    }

    [Fact]
    public async Task Every_order_gives_each_form_once_over_all_pages()
    {
        var other = await OtherTenantId();
        // .NET and PostgreSQL do not agree on the order of these.
        string[] names = ["a-b", "ab", "A c", "_x", "é", "Z", "", "same", "same"];
        foreach (var tenant in new[] { PostgresFixture.TenantId, other })
        {
            var type = await Type(tenant, tenant == other ? "B type" : "A type");
            await Add(tenant, [.. names.Select((name, i) => new Form { FormTypeId = type.Id, Name = name, SubmittedAt = i % 2 == 0 ? Time.AddHours(i) : null })]);
        }

        foreach (var field in new[] { "createdAt", "updatedAt", "submittedAt", "name", "typeTitle" })
        foreach (var sort in new[] { field, $"-{field}" })
        {
            var rows = new List<JsonNode?>();
            for (var page = 1; page <= 5; page++)
            {
                var body = await Body(await Anonymous.GetAsync($"{Forms}?sort={sort}&pageSize=4&page={page}"));
                Assert.Equal((18, page, 4), ((int)body["total"]!, (int)body["page"]!, (int)body["pageSize"]!));
                rows.AddRange(body["items"]!.AsArray());
            }

            Assert.Equal(18, rows.Select(x => (Guid)x!["id"]!).Distinct().Count());
            if (field is "name" or "typeTitle") continue;
            var keys = rows.Select(x => (DateTime?)x![field]).ToList();
            var known = keys.Where(x => x is not null);
            Assert.Equal([.. sort == field ? known.Order() : known.OrderDescending(), .. keys.Where(x => x is null)], keys);
        }
        Assert.Equal(
            ["A type", "B type"],
            (await Rows(await Anonymous.GetAsync($"{Forms}?sort=typeTitle"))).Select(x => (string)x!["formType"]!["title"]!).Distinct());
    }

    [Fact]
    public async Task Batteries_have_their_orders_too()
    {
        var other = await OtherTenantId();
        foreach (var (tenant, title, names) in new[] { (PostgresFixture.TenantId, "B", new[] { "d", "a" }), (other, "A", ["c", "b"]) })
        {
            var type = new BatteryType { Title = title, TenantId = tenant };
            await Add(tenant, [type, .. names.Select(name => new Battery { BatteryTypeId = type.Id, Name = name })]);
        }

        Assert.Equal(["b", "c", "a", "d"], await Names(Batteries));
        Assert.Equal(["d", "a", "c", "b"], await Names($"{Batteries}?sort=updatedAt"));
        Assert.Equal(["a", "b", "c", "d"], await Names($"{Batteries}?sort=name"));
        Assert.Equal(["c", "d"], (await Names($"{Batteries}?sort=name&pageSize=2&page=2")));
        Assert.Equal(["b", "c", "a", "d"], await Names($"{Batteries}?sort=typeTitle"));
    }

    [Fact]
    public async Task The_filters_work_across_tenants()
    {
        var other = await OtherTenantId();
        var ours = await Type(PostgresFixture.TenantId, "Mood");
        var theirs = await Type(other, "Sleep");
        await Add(PostgresFixture.TenantId, new Form { FormTypeId = ours.Id, Name = "spring" }, new Form { FormTypeId = ours.Id, Name = "done", SubmittedAt = Time });
        await Add(other, new Form { FormTypeId = theirs.Id, Name = "Spring 2" });

        Assert.Equal(["Spring 2", "spring"], await Names($"{Forms}?search=SPRING"));
        Assert.Equal(["Spring 2"], await Names($"{Forms}?formTypeId={theirs.Id}"));
        Assert.Equal(["done"], await Names($"{Forms}?status=submitted"));
        Assert.Empty(await Names($"{Forms}?page=9"));
        await Errors(await Anonymous.GetAsync($"{Forms}?sort=secret"));
        await Errors(await Anonymous.GetAsync($"{Batteries}?pageSize=101"));
    }

    [Fact]
    public async Task The_types_of_every_tenant_come_by_title_with_their_tenant()
    {
        var other = await OtherTenantId();
        var ours = await Type(PostgresFixture.TenantId, "b ours");
        var theirs = await Type(other, "A theirs");
        var hidden = await Type(other, "Hidden", isPublic: false);
        await Add(other, new Form { FormTypeId = theirs.Id },
            new BatteryType { Title = "Their battery", FormTypeIds = [theirs.Id], TenantId = other },
            new BatteryType { Title = "Private battery", FormTypeIds = [hidden.Id], TenantId = other },
            new BatteryType { Title = "Empty battery", TenantId = other });

        Assert.True(JsonEquals(await Body(await Anonymous.GetAsync($"{Forms}/counts")),
            $$"""[{"formTypeId":"{{theirs.Id}}","title":"A theirs","count":1},{"formTypeId":"{{ours.Id}}","title":"b ours","count":0}]"""));
        Assert.True(JsonEquals(await Body(await Anonymous.GetAsync("/api/public/form-types/options")),
            $$"""[{"id":"{{theirs.Id}}","title":"A theirs","isPublic":true,"tenantId":"{{other}}"},{"id":"{{ours.Id}}","title":"b ours","isPublic":true,"tenantId":"{{PostgresFixture.TenantId}}"}]"""));
        var battery = Assert.Single((await Body(await Anonymous.GetAsync("/api/public/battery-types/options"))).AsArray());
        Assert.Equal(("Their battery", other), ((string?)battery!["title"], (Guid)battery["tenantId"]!));
    }

    [Fact]
    public async Task A_tenant_whose_database_is_gone_or_not_made_yet_does_not_hide_the_others()
    {
        await using (var db = Catalog())
        {
            db.AddRange(
                new CatalogTenant { Id = Guid.CreateVersion7(), Name = "Gone", ProvisionedAt = Time },
                new CatalogTenant { Id = Guid.CreateVersion7(), Name = "New" });
            await db.SaveChangesAsync();
        }
        var type = await Type(PostgresFixture.TenantId, "Ours");
        await Add(PostgresFixture.TenantId, new Form { FormTypeId = type.Id, Name = "here" });

        Assert.Equal(["here"], await Names(Forms));
    }
}
