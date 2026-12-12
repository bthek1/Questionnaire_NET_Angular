using System.Net.Http.Json;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

// The lists of every form and battery that visitors without an account may read.
public class PublicInstanceTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string Forms = "/api/public/form-instances";
    private const string Batteries = "/api/public/battery-instances";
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
            AnswersJson = """{"q1": "secret answer"}""",
        });
        return (battery, first, second);
    }

    [Fact]
    public async Task Visitors_see_every_form_complete_or_not_newest_first()
    {
        var type = await Seed(NewType("Mood"));
        await Seed(new Form { FormTypeId = type.Id, Name = "pending" });
        await Seed(new Form { FormTypeId = type.Id, Name = "started", StartedAt = Time });
        await Seed(new Form { FormTypeId = type.Id, Name = "submitted", StartedAt = Time, SubmittedAt = Time });
        await Seed(new Form { FormTypeId = type.Id, Name = "public", IsPublic = true });

        var list = (await Body(await Anonymous.GetAsync(Forms))).AsArray();

        Assert.Equal(["public", "submitted", "started", "pending"], list.Select(f => (string?)f!["name"]));
        Assert.Equal([false, true, true, false], list.Select(f => f!["startedAt"] is not null));
        Assert.Equal([false, true, false, false], list.Select(f => f!["submittedAt"] is not null));
        Assert.Equal([true, false, false, false], list.Select(f => (bool)f!["isPublic"]!));
        Assert.All(list, f => Assert.Equal("Mood", (string?)f!["formTypeTitle"]));
    }

    [Fact]
    public async Task Visitors_see_every_battery_with_its_slots_in_order()
    {
        await SeedBattery();
        await SeedBattery(firstDone: Time);
        await SeedBattery(firstDone: Time, secondDone: Time);

        var list = (await Body(await Anonymous.GetAsync(Batteries))).AsArray();

        Assert.Equal([true, false, false], list.Select(b => (bool)b!["isComplete"]!));
        Assert.Equal([2, 1, 0], list.Select(b => b!["forms"]!.AsArray().Count(s => s!["submittedAt"] is not null)));
        Assert.All(list, b =>
        {
            Assert.Equal(("Intake", "Cohort"), ((string?)b!["batteryTypeTitle"], (string?)b["name"]));
            Assert.Equal(["Slot A", "Slot B"], b["forms"]!.AsArray().Select(s => (string?)s!["formTypeTitle"]));
        });
    }

    [Fact]
    public async Task A_battery_without_slots_is_not_complete()
    {
        var type = await Seed(new BatteryType { Title = "Empty" });
        await Seed(new Battery { BatteryTypeId = type.Id });

        var battery = (await Body(await Anonymous.GetAsync(Batteries))).AsArray().Single()!;

        Assert.False((bool)battery["isComplete"]!);
        Assert.Empty(battery["forms"]!.AsArray());
    }

    [Fact]
    public async Task The_lists_hold_every_owners_rows()
    {
        await SeedBattery();
        var other = await SignedInClient("other@example.com");
        var type = await Body(await other.PostAsJsonAsync("/api/form-types", new { title = "Theirs" }));
        await other.PostAsJsonAsync("/api/forms", new { formTypeId = (Guid)type["id"]! });
        var batteryType = await Body(await other.PostAsJsonAsync("/api/battery-types", new { title = "Their battery" }));
        await other.PostAsJsonAsync("/api/batteries", new { batteryTypeId = (Guid)batteryType["id"]! });

        var forms = (await Body(await Anonymous.GetAsync(Forms))).AsArray();
        var batteries = (await Body(await Anonymous.GetAsync(Batteries))).AsArray();

        Assert.Equal(["Slot A", "Slot B", "Theirs"], forms.Select(f => (string?)f!["formTypeTitle"]).Order());
        Assert.Equal(["Intake", "Their battery"], batteries.Select(b => (string?)b!["batteryTypeTitle"]).Order());
    }

    // A share token reads and writes the answers, so one in these lists would open every form.
    [Fact]
    public async Task The_lists_hold_no_token_answers_or_owner()
    {
        var (battery, first, second) = await SeedBattery(firstDone: Time);

        var forms = await Anonymous.GetAsync(Forms);
        var batteries = await Anonymous.GetAsync(Batteries);

        Assert.Equal(["id", "formTypeTitle", "name", "startedAt", "submittedAt", "isPublic", "createdAt"],
            (await Body(forms))[0]!.AsObject().Select(p => p.Key));
        var row = (await Body(batteries))[0]!.AsObject();
        Assert.Equal(["id", "batteryTypeTitle", "name", "forms", "isComplete", "createdAt"], row.Select(p => p.Key));
        Assert.Equal(["formTypeTitle", "startedAt", "submittedAt"], row["forms"]![0]!.AsObject().Select(p => p.Key));
        foreach (var r in new[] { forms, batteries })
        {
            var text = await r.Content.ReadAsStringAsync();
            foreach (var token in new[] { battery.ShareToken, first.ShareToken, second.ShareToken })
                Assert.DoesNotContain(token.ToString(), text);
            Assert.DoesNotContain("secret answer", text);
            Assert.DoesNotContain(PostgresFixture.OwnerId.ToString(), text);
        }
    }

    [Fact]
    public async Task A_listed_private_form_still_cannot_be_opened()
    {
        var type = await Seed(NewType());
        await Seed(new Form { FormTypeId = type.Id });
        var id = (Guid)(await Body(await Anonymous.GetAsync(Forms)))[0]!["id"]!;

        Assert.Equal(404, (int)(await Anonymous.GetAsync($"/api/public/forms/{id}")).StatusCode);
        Assert.Equal(404, (int)(await Anonymous.PostAsync($"/api/public/forms/{id}/responses", null)).StatusCode);
        Assert.Equal(404, (int)(await Anonymous.GetAsync($"/api/forms/by-token/{id}")).StatusCode);
        Assert.Equal(401, (int)(await Anonymous.GetAsync($"/api/forms/{id}")).StatusCode);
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

        Assert.Equal("[]", (await Body(await Anonymous.GetAsync(Forms))).ToJsonString());
        Assert.Equal("[]", (await Body(await Anonymous.GetAsync(Batteries))).ToJsonString());
    }
}
