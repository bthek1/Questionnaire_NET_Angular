using System.Net.Http.Json;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

// The public page of a tenant: its public forms and batteries, for everyone.
public class PublicInstanceTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string Forms = $"{Public}/forms";
    private const string Batteries = $"{Public}/batteries";
    private static readonly DateTime Time = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private async Task<(Battery Battery, Form First, Form Second)> SeedBattery(DateTime? firstDone = null, DateTime? secondDone = null)
    {
        var a = await Seed(NewType("Slot A"));
        var b = await Seed(NewType("Slot B"));
        var type = await Seed(new BatteryType { Title = "Intake", FormTypeIds = [a.Id, b.Id] });
        var battery = await Seed(new Battery { BatteryTypeId = type.Id, Name = "Cohort" });
        // Stored in reverse, so the list has to sort the slots.
        var second = await Seed(new Form { FormTypeId = b.Id, BatteryId = battery.Id, BatteryOrder = 1, SubmittedAt = secondDone });
        var first = await Seed(new Form
        {
            FormTypeId = a.Id, BatteryId = battery.Id, BatteryOrder = 0, StartedAt = firstDone, SubmittedAt = firstDone,
            AnswersJson = """{"q1": "secret answer"}""", MetricsJson = """{"m": "secret answer"}""", FormJsonSnapshot = """{"title": "secret answer"}""",
        });
        return (battery, first, second);
    }

    [Fact]
    public async Task Visitors_get_the_form_count_of_every_type_of_the_tenant()
    {
        var other = await SignedInClient("other@example.com");
        await other.PostAsJsonAsync("/api/form-types", new { title = "Theirs", formJson = new { } });
        await Seed(NewType("Unused"));
        var mine = await Seed(NewType("Mine"));
        await Seed(new Form { FormTypeId = mine.Id });
        await Seed(new Form { FormTypeId = mine.Id, SubmittedAt = Time });
        await using (var db = Db())
        {
            db.Add(new FormType { Title = "Ownerless", FormJson = "{}" });
            await db.SaveChangesAsync();
        }

        var counts = (await Body(await Anonymous.GetAsync($"{Forms}/counts"))).AsArray();

        Assert.Equal([("Mine", 2), ("Unused", 0)], counts.Select(c => ((string)c!["title"]!, (int)c["count"]!)).Order());
        Assert.All(counts, c => Assert.Equal(["formTypeId", "title", "count"], c!.AsObject().Select(p => p.Key)));
    }

    [Fact]
    public async Task Visitors_see_every_form_complete_or_not_newest_first()
    {
        var type = await Seed(NewType("Mood"));
        await Seed(new Form { FormTypeId = type.Id, Name = "pending" });
        await Seed(new Form { FormTypeId = type.Id, Name = "started", StartedAt = Time });
        await Seed(new Form { FormTypeId = type.Id, Name = "submitted", StartedAt = Time, SubmittedAt = Time });

        var list = (await Rows(await Anonymous.GetAsync(Forms)));

        Assert.Equal(["submitted", "started", "pending"], list.Select(f => (string?)f!["name"]));
        Assert.Equal([true, true, false], list.Select(f => f!["startedAt"] is not null));
        Assert.Equal([true, false, false], list.Select(f => f!["submittedAt"] is not null));
        Assert.All(list, f => Assert.Equal("Mood", (string?)f!["formType"]!["title"]));
    }

    [Fact]
    public async Task Visitors_see_every_battery_with_its_slots_in_order()
    {
        await SeedBattery();
        await SeedBattery(firstDone: Time);
        await SeedBattery(firstDone: Time, secondDone: Time);

        var list = (await Rows(await Anonymous.GetAsync(Batteries)));

        Assert.Equal([true, false, false], list.Select(b => (bool)b!["isComplete"]!));
        Assert.Equal([2, 1, 0], list.Select(b => b!["forms"]!.AsArray().Count(s => s!["submittedAt"] is not null)));
        Assert.All(list, b =>
        {
            Assert.Equal(("Intake", "Cohort"), ((string?)b!["batteryTypeName"], (string?)b["name"]));
            Assert.Equal(["Slot A", "Slot B"], b["forms"]!.AsArray().Select(s => (string?)s!["formTypeName"]));
        });
    }

    [Fact]
    public async Task A_battery_without_slots_is_not_complete()
    {
        var type = await Seed(new BatteryType { Title = "Empty" });
        await Seed(new Battery { BatteryTypeId = type.Id });

        var battery = (await Rows(await Anonymous.GetAsync(Batteries))).Single()!;

        Assert.False((bool)battery["isComplete"]!);
        Assert.Empty(battery["forms"]!.AsArray());
    }

    [Fact]
    public async Task A_public_page_holds_the_rows_of_one_tenant()
    {
        await SeedBattery();
        var (other, theirPage) = await OtherTenant();
        var type = await Body(await other.PostAsJsonAsync("/api/form-types", new { title = "Theirs" }));
        await other.PostAsJsonAsync("/api/forms", new { formTypeId = (Guid)type["id"]! });
        var batteryType = await Body(await other.PostAsJsonAsync("/api/battery-types", new { title = "Their battery", formTypeIds = new[] { (Guid)type["id"]! } }));
        await other.PostAsJsonAsync("/api/batteries", new { batteryTypeId = (Guid)batteryType["id"]! });

        async Task<string[]> Titles(string page) =>
        [
            .. (await Rows(await Anonymous.GetAsync($"{page}/forms"))).Select(f => (string)f!["formType"]!["title"]!).Order(),
            .. (await Rows(await Anonymous.GetAsync($"{page}/batteries"))).Select(b => (string)b!["batteryTypeName"]!),
            .. (await Body(await Anonymous.GetAsync($"{page}/forms/counts"))).AsArray().Select(c => (string)c!["title"]!).Order(),
            .. (await Body(await Anonymous.GetAsync($"{page}/form-types/options"))).AsArray().Select(t => (string)t!["title"]!),
            .. (await Body(await Anonymous.GetAsync($"{page}/battery-types/options"))).AsArray().Select(t => (string)t!["title"]!),
        ];

        Assert.Equal(["Slot A", "Slot B", "Intake", "Slot A", "Slot B", "Slot A", "Slot B", "Intake"], await Titles(Public));
        Assert.Equal(["Theirs", "Theirs", "Their battery", "Theirs", "Theirs", "Their battery"], await Titles(theirPage));
    }

    // Its users see what everyone sees, so they can check what is public.
    [Fact]
    public async Task The_page_is_the_same_for_visitors_owners_and_other_tenants()
    {
        await SeedBattery(firstDone: Time);
        var (other, _) = await OtherTenant();

        foreach (var url in new[] { Forms, Batteries, $"{Forms}/counts", $"{Public}/form-types/options", $"{Public}/battery-types/options", Public })
        {
            var expected = await Anonymous.GetStringAsync(url);
            Assert.Equal(expected, await Client.GetStringAsync(url));
            Assert.Equal(expected, await other.GetStringAsync(url));
        }
    }

    // A tenant is called after the email of its first user until someone renames it.
    [Fact]
    public async Task The_page_shows_the_name_of_the_tenant_unless_it_is_an_email_address()
    {
        var (other, theirPage) = await OtherTenant();

        var unnamed = await Anonymous.GetStringAsync(theirPage);
        await other.PatchAsJsonAsync("/api/tenant", new { name = "Riverside Clinic" });

        Assert.DoesNotContain("@", unnamed);
        Assert.Contains("\"name\":null", unnamed);
        Assert.Equal("Riverside Clinic", (string?)(await Body(await Anonymous.GetAsync(theirPage)))["name"]);
        Assert.Equal("Fixture tenant", (string?)(await Body(await Anonymous.GetAsync(Public)))["name"]);
    }

    [Fact]
    public async Task An_unknown_tenant_is_404_for_everyone()
    {
        var nobody = $"/api/tenants/{Guid.NewGuid()}";

        foreach (var client in new[] { Anonymous, Client })
        foreach (var path in new[] { "", "/forms", "/forms/counts", "/batteries", "/form-types/options", "/battery-types/options", $"/forms/by-token/{Guid.NewGuid()}" })
            await AssertProblem(await client.GetAsync(nobody + path), 404, "Organisation not found.");
        await AssertProblem(await Anonymous.PostAsJsonAsync($"{nobody}/forms", new { formTypeId = Guid.NewGuid() }), 404, "Organisation not found.");
    }

    // The only tokens in these lists are those of open forms, in the list of forms.
    [Fact]
    public async Task The_lists_hold_no_answers_owner_or_token_of_a_submitted_form()
    {
        var (battery, first, second) = await SeedBattery(firstDone: Time);

        var forms = await Anonymous.GetAsync(Forms);
        var batteries = await Anonymous.GetAsync(Batteries);

        foreach (var form in await Rows(forms))
        {
            Assert.Equal((Guid)form!["id"]! == second.Id ? second.ShareToken : Guid.Empty, (Guid)form["shareToken"]!);
            foreach (var blank in new[] { form["answers"], form["metrics"], form["surveyJsonSnapshot"], form["formType"]!["formJson"] })
                Assert.Equal("{}", blank!.ToJsonString());
        }
        var row = (await Rows(batteries))[0]!;
        Assert.Equal(Guid.Empty, (Guid)row["shareToken"]!);
        Assert.All(row["forms"]!.AsArray(), slot => Assert.Equal(Guid.Empty, (Guid)slot!["shareToken"]!));
        foreach (var r in new[] { forms, batteries })
        {
            var text = await r.Content.ReadAsStringAsync();
            foreach (var token in new[] { battery.ShareToken, first.ShareToken })
                Assert.DoesNotContain(token.ToString(), text);
            Assert.DoesNotContain("secret answer", text);
            Assert.DoesNotContain(PostgresFixture.OwnerId.ToString(), text);
            Assert.DoesNotContain(PostgresFixture.TenantId.ToString(), text);
        }
    }

    [Fact]
    public async Task The_owner_endpoints_give_only_their_own_rows_in_full()
    {
        var (battery, first, _) = await SeedBattery(firstDone: Time);
        var other = await SignedInClient("other@example.com");

        var form = (await Rows(await Client.GetAsync("/api/forms"))).Single(f => (Guid)f!["id"]! == first.Id)!;
        Assert.Equal(first.ShareToken, (Guid)form["shareToken"]!);
        Assert.Equal("secret answer", (string?)form["answers"]!["q1"]);
        Assert.Equal(battery.ShareToken, (Guid)(await Rows(await Client.GetAsync("/api/batteries")))[0]!["shareToken"]!);
        foreach (var url in new[] { "/api/forms", "/api/batteries" })
        {
            Assert.Equal("[]", (await Rows(await other.GetAsync(url))).ToJsonString());
            Assert.Equal(401, (int)(await Anonymous.GetAsync(url)).StatusCode);
        }
    }

    [Fact]
    public async Task Rows_without_an_owner_stay_hidden()
    {
        await using (var db = Db())
        {
            var type = NewType();
            var batteryType = new BatteryType { Title = "Old" };
            db.AddRange(type, batteryType, new Form { FormType = type }, new Battery { BatteryType = batteryType });
            await db.SaveChangesAsync();
        }

        Assert.Equal("[]", (await Rows(await Anonymous.GetAsync(Forms))).ToJsonString());
        Assert.Equal("[]", (await Rows(await Anonymous.GetAsync(Batteries))).ToJsonString());
    }
}
