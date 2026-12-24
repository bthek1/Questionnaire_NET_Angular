using System.Net;
using FormBuilder.Mobile.Core.Batteries;
using FormBuilder.Mobile.Core.Bridge;
using FormBuilder.Mobile.Core.Links;
using FormBuilder.Mobile.Core.Lists;

namespace FormBuilder.Mobile.Tests;

// What signing in changes on the lists and for a link to a private form.
public class OwnListTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Token = Guid.NewGuid();
    private readonly FakeNavigator _navigator = new();

    private static string Page(params string[] items) => $$"""{"items":[{{string.Join(",", items)}}],"total":{{items.Length}},"page":1,"pageSize":25}""";

    private static string Form(string name, bool isPublic, bool submitted = false) =>
        $$"""{"name":"{{name}}","formType":{"title":"Intake","isPublic":{{(isPublic ? "true" : "false")}}},"tenantId":"{{Tenant}}","shareToken":"{{Token}}","submittedAt":{{(submitted ? "\"2026-12-01T00:00:00Z\"" : "null")}}}""";

    private static string Battery(bool complete) =>
        $$"""{"name":"B","batteryTypeName":"T","forms":[],"isComplete":{{(complete ? "true" : "false")}},"isPublic":false,"tenantId":"{{Tenant}}","shareToken":"{{Token}}"}""";

    private FormListViewModel Forms(FakeServer s) => new(s.Connections, s.Settings, s.Build, _navigator);

    [Fact]
    public async Task Signed_in_the_list_is_the_own_organisations_with_private_forms_that_open()
    {
        var server = new FakeServer { Answer = _ => FakeHandler.Json(Page(Form("Private", false), Form("Public", true), Form("", true, submitted: true))) };
        var vm = Forms(server);
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Equal("GET /api/forms?page=1&pageSize=25", server.Requests.Last().Call);
        Assert.Equal((true, true), (vm.HasScopes, vm.IsOwn));
        Assert.Equal(["Private", "Public", "\u2014"], vm.Items.Select(r => r.Name));
        Assert.Equal([true, false, false], vm.Items.Select(r => r.IsPrivate));
        Assert.Equal([true, true, false], vm.Items.Select(r => r.CanOpen));
        await vm.OpenCommand.ExecuteAsync(vm.Items[0]);
        Assert.Equal((new ShareLink(Tenant, Token), "Private"), Assert.Single(_navigator.Opened));

        vm.Scope = vm.ScopeChoices[1];
        await FakeServer.UntilAsync(() => server.Count("GET /api/public/forms?page=1&pageSize=25") == 1);
        Assert.True(vm.IsPublic);
    }

    [Fact]
    public async Task Own_batteries_open_until_they_are_complete()
    {
        var server = new FakeServer { Answer = _ => FakeHandler.Json(Page(Battery(false), Battery(true))) };
        var vm = new BatteryListViewModel(server.Connections, server.Settings, server.Build, _navigator);
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Equal("GET /api/batteries?page=1&pageSize=25", server.Requests.Last().Call);
        foreach (var row in vm.Items) await vm.OpenCommand.ExecuteAsync(row);
        Assert.Equal(new ShareLink(Tenant, Token), Assert.Single(_navigator.Batteries));
        Assert.True(vm.NeedsReload && vm.Items[0].IsPrivate);
    }

    [Fact]
    public async Task The_public_list_of_one_organisation_has_no_choice()
    {
        var server = new FakeServer { Answer = _ => FakeHandler.Json(Page()) };
        var vm = Forms(server);
        vm.Tenant = Tenant;
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.False(vm.HasScopes);
        Assert.StartsWith($"GET /api/tenants/{Tenant}/forms?", server.Requests.Last().Call);
    }

    [Fact]
    public async Task Falls_back_to_the_visitors_list_when_the_session_has_ended()
    {
        var server = await new FakeServer().LoadedAsync();
        server.Email = null;
        server.Answer = r => r.RequestUri!.AbsolutePath == "/api/forms"
            ? FakeHandler.Json(FakeServer.Expired, HttpStatusCode.Unauthorized)
            : FakeHandler.Json(Page(Form("Public", true)));
        var vm = Forms(server);
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Equal((false, false, null, "Public"), (vm.HasScopes, vm.IsLoading, vm.Error, vm.Items.Single().Name));
    }

    [Fact]
    public async Task Loads_again_on_return_after_signing_in_or_out()
    {
        var server = new FakeServer(signedIn: false) { Answer = _ => FakeHandler.Json(Page(Form("A", true))) };
        var vm = Forms(server);
        await vm.LoadCommand.ExecuteAsync(null);
        await vm.ReturnCommand.ExecuteAsync(null);
        Assert.Single(server.Requests);
        await server.Session.LoginAsync("a@example.com", "p");
        await vm.ReturnCommand.ExecuteAsync(null);
        Assert.True(vm.IsOwn);
        vm.Scope = vm.ScopeChoices[1];
        await FakeServer.UntilAsync(() => !vm.IsLoading);
        await server.Session.LogoutAsync();
        await vm.ReturnCommand.ExecuteAsync(null);
        Assert.Equal((false, vm.ScopeChoices[0]), (vm.HasScopes, vm.Scope));
        Assert.StartsWith("GET /api/public/forms?", server.Requests.Last().Call);
    }

    [Fact]
    public async Task An_old_link_to_a_private_form_opens_after_signing_in()
    {
        var server = new FakeServer(signedIn: false);
        server.Answer = r => r.RequestUri!.AbsolutePath.StartsWith("/api/share-links") && !server.Session.IsSignedIn
            ? new(HttpStatusCode.NotFound)
            : FakeHandler.Json($$"""{"tenantId":"{{Tenant}}"}""");
        var vm = new OpenLinkViewModel(server.Connections, server.Settings, server.Build, _navigator) { Text = $"/take/{Token}" };
        await vm.OpenCommand.ExecuteAsync(null);
        Assert.Equal(("Form not found.", true), (vm.Error, vm.CanSignIn));
        await vm.SignInCommand.ExecuteAsync(null);
        await vm.ReturnCommand.ExecuteAsync(null);
        Assert.Empty(_navigator.Opened);

        await server.Session.LoginAsync("a@example.com", "p");
        await vm.ReturnCommand.ExecuteAsync(null);
        await vm.ReturnCommand.ExecuteAsync(null);
        Assert.Equal(new ShareLink(Tenant, Token), Assert.Single(_navigator.Opened).Link);
        Assert.False(vm.HasError || vm.CanSignIn);
    }

    [Fact]
    public async Task A_private_battery_opens_after_signing_in_and_another_organisations_stays_not_found()
    {
        var found = false;
        var server = new FakeServer(signedIn: false);
        server.Answer = r => !r.RequestUri!.AbsolutePath.Contains("/batteries/") ? new(HttpStatusCode.OK)
            : found ? FakeHandler.Json("""{"name":"B","forms":[]}""") : new(HttpStatusCode.NotFound);
        var vm = new BatteryViewModel(server.Connections, server.Settings, server.Build, _navigator);
        await vm.OpenAsync(new ShareLink(Tenant, Token));
        Assert.Equal(("Battery not found.", true), (vm.Error, vm.CanSignIn));
        await vm.SignInCommand.ExecuteAsync(null);
        await server.Session.LoginAsync("a@example.com", "p");
        await vm.ReturnCommand.ExecuteAsync(null);
        Assert.Equal(("Battery not found.", false), (vm.Error, vm.CanSignIn));

        found = true;
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Equal((null, "B"), (vm.Error, vm.Title));
    }
}
