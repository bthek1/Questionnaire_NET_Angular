using System.Net;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Lists;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Tests;

public class OrganisationListTests
{
    private static readonly BuildInfo Build = new("http://10.0.2.2:4200", AllowPlainHttp: true);
    private static readonly Guid Tenant = Guid.NewGuid();
    private const string Empty = """{"items":[],"total":0,"page":1,"pageSize":25}""";

    private static (ListViewModel, FakeHandler, FakeNavigator) Model(string kind, Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var handler = new FakeHandler(answer);
        var navigator = new FakeNavigator();
        var connections = new Connections(new CookieJar(new MemoryStore()), _ => handler);
        ListViewModel model = kind == "forms"
            ? new FormListViewModel(connections, new MemorySettings(), Build, navigator)
            : new BatteryListViewModel(connections, new MemorySettings(), Build, navigator);
        return (model, handler, navigator);
    }

    [Theory]
    [InlineData("forms", "batteries")]
    [InlineData("batteries", "forms")]
    public async Task Lists_one_organisation_and_leads_to_its_other_list(string kind, string other)
    {
        var (vm, handler, navigator) = Model(kind, _ => FakeHandler.Json(Empty));
        vm.Tenant = Tenant;

        await vm.LoadCommand.ExecuteAsync(null);
        await vm.SeeOtherCommand.ExecuteAsync(null);

        Assert.Equal($"/api/tenants/{Tenant}/{kind}?page=1&pageSize=25", handler.Paths.Single());
        Assert.Equal($"The public {kind} of organisation {Tenant}.", vm.Intro);
        Assert.Equal($"See the public {other}", vm.OtherLabel);
        Assert.Equal((other, Tenant), Assert.Single(navigator.Lists));
        Assert.True(vm.IsEmpty);
    }

    [Theory]
    [InlineData("forms")]
    [InlineData("batteries")]
    public async Task Says_when_the_organisation_does_not_exist(string kind)
    {
        var (vm, _, _) = Model(kind, _ => FakeHandler.Json("""{"title":"Not found","status":404}""", HttpStatusCode.NotFound));
        vm.Tenant = Tenant;

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Organisation not found.", vm.Error);
        Assert.False(vm.IsEmpty || vm.IsLoading);
    }

    [Theory]
    [InlineData("forms")]
    [InlineData("batteries")]
    public async Task The_list_of_every_organisation_has_no_intro_and_no_other_list(string kind)
    {
        var (vm, handler, navigator) = Model(kind, _ => FakeHandler.Json("{}", HttpStatusCode.NotFound));

        await vm.LoadCommand.ExecuteAsync(null);
        await vm.SeeOtherCommand.ExecuteAsync(null);

        Assert.StartsWith($"/api/public/{kind}?", handler.Paths.Single());
        Assert.False(vm.HasTenant);
        Assert.Equal($"Could not load the {kind}.", vm.Error);
        Assert.Empty(navigator.Lists);
    }
}
