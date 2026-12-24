using System.Net;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Batteries;
using FormBuilder.Mobile.Core.Bridge;
using FormBuilder.Mobile.Core.Lists;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Tests;

public class BatteryTests
{
    private static readonly BuildInfo Build = new("http://10.0.2.2:4200", AllowPlainHttp: true);
    private static readonly ShareLink Link = new(Guid.NewGuid(), Guid.NewGuid());
    private static readonly Guid First = Guid.NewGuid();
    private static readonly Guid Second = Guid.NewGuid();
    private const string Now = "2026-12-01T00:00:00Z";

    private static string Slot(int order, Guid token, string name, bool started = false, bool submitted = false) =>
        $$"""{"order":{{order}},"formId":"{{Guid.NewGuid()}}","shareToken":"{{token}}","formTypeName":"{{name}}","startedAt":{{(started ? $"\"{Now}\"" : "null")}},"submittedAt":{{(submitted ? $"\"{Now}\"" : "null")}}}""";

    private static string Battery(string name, bool complete, params string[] slots) =>
        $$"""{"id":"{{Guid.NewGuid()}}","name":"{{name}}","batteryTypeName":"Intake set","isComplete":{{(complete ? "true" : "false")}},"forms":[{{string.Join(",", slots)}}]}""";

    private static Connections Connect(FakeHandler handler) => new(new CookieJar(new MemoryStore()), _ => handler);

    private static BatteryViewModel Take(FakeHandler handler) => new(Connect(handler), new MemorySettings(), Build, new FakeNavigator());

    [Fact]
    public async Task Goes_through_the_forms_in_order_and_ends_all_done()
    {
        var submitted = 0;
        // Out of order on the wire: the order field decides.
        var handler = new FakeHandler(_ => FakeHandler.Json(Battery("Ann", submitted == 2,
            Slot(1, Second, "Mood", submitted: submitted > 1), Slot(0, First, "Intake", submitted: submitted > 0))));
        var vm = Take(handler);

        await vm.OpenAsync(Link);
        Assert.Equal($"/api/tenants/{Link.Tenant}/batteries/by-token/{Link.Token}", handler.Paths.Single());
        Assert.Equal(("Ann", "Survey 1 of 2", "Intake", new ShareLink(Link.Tenant, First)), (vm.Title, vm.Progress, vm.SlotName, vm.Slot));
        Assert.True(vm.HasSlot);

        submitted = 1;
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Equal(("Survey 2 of 2", "Mood", new ShareLink(Link.Tenant, Second)), (vm.Progress, vm.SlotName, vm.Slot));
        Assert.False(vm.IsDone);

        submitted = 2;
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.True(vm.IsDone);
        Assert.False(vm.HasSlot || vm.HasError || vm.IsLoading);
    }

    [Fact]
    public async Task Says_when_the_battery_is_not_found()
    {
        var vm = Take(new FakeHandler(_ => FakeHandler.Json("""{"title":"Not found","status":404}""", HttpStatusCode.NotFound)));
        await vm.OpenAsync(Link);
        Assert.Equal(("Battery not found.", "The link may be invalid, or the battery has been removed or is private.", false), (vm.Error, vm.Hint, vm.CanRetry));
        Assert.False(vm.HasSlot || vm.IsDone);
    }

    [Fact]
    public async Task Offers_to_try_again_when_the_server_cannot_be_reached()
    {
        var down = true;
        var vm = Take(new FakeHandler(_ => down ? throw new HttpRequestException("down") : FakeHandler.Json(Battery("", false, Slot(0, First, "Intake")))));
        await vm.OpenAsync(Link);
        Assert.Equal(("Could not reach the server.", true), (vm.Error, vm.CanRetry));

        down = false;
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.True(vm.HasSlot);
        Assert.Equal((null, false, "Battery"), (vm.Error, vm.CanRetry, vm.Title));
    }

    [Fact]
    public async Task The_list_shows_status_and_progress()
    {
        var handler = new FakeHandler(_ => FakeHandler.Json($$"""
            {"total":3,"page":1,"pageSize":25,"items":[
              {{Battery("New", false, Slot(0, Guid.Empty, "A"), Slot(1, Guid.Empty, "B"))}},
              {{Battery("", false, Slot(0, Guid.Empty, "A", true, true), Slot(1, Guid.Empty, "B"))}},
              {{Battery("Done", true, Slot(0, Guid.Empty, "A", true, true))}}]}
            """));
        var vm = new BatteryListViewModel(Connect(handler), new MemorySettings(), Build, new FakeNavigator());
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal("/api/public/batteries?page=1&pageSize=25", handler.Paths.Single());
        Assert.Equal(["Pending", "In progress", "Complete"], vm.Items.Select(r => r.StatusLabel));
        Assert.Equal(["New", "\u2014", "Done"], vm.Items.Select(r => r.Name));
        Assert.Equal("Intake set, 1 of 2 submitted", vm.Items[1].Details);
        Assert.Equal(["All", "Pending", "In progress", "Complete"], vm.StatusChoices.Select(c => c.Label));
    }

    [Fact]
    public async Task The_list_says_when_it_is_empty_or_fails_and_sends_its_filters()
    {
        var fail = false;
        var handler = new FakeHandler(_ => fail ? throw new HttpRequestException("down") : FakeHandler.Json("""{"items":[],"total":0}"""));
        var vm = new BatteryListViewModel(Connect(handler), new MemorySettings(), Build, new FakeNavigator());
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.True(vm.IsEmpty);
        Assert.Equal("No batteries yet.", vm.EmptyText);

        vm.Status = BatteryListViewModel.Statuses[3];
        vm.Sort = BatteryListViewModel.Sorts[2];
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Contains("sort=name", handler.Paths[^1]);
        Assert.Contains("status=submitted", handler.Paths[^1]);

        fail = true;
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Equal("Could not load the batteries.", vm.Error);
    }
}
