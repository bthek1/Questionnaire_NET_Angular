using System.Net;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Session;
using FormBuilder.Mobile.Core.ViewModels;

namespace FormBuilder.Mobile.Tests;

public class HealthViewModelTests
{
    private static readonly BuildInfo Debug = new("http://10.0.2.2:4200", AllowPlainHttp: true);
    private static readonly BuildInfo Release = new("https://forms.example.com", AllowPlainHttp: false);

    private static HealthViewModel Model(FakeHandler handler, BuildInfo? build = null, MemorySettings? settings = null) =>
        new(new Connections(new CookieJar(new MemoryStore()), _ => handler), settings ?? new MemorySettings(), build ?? Debug);

    private static FakeHandler Ok() => new(_ => FakeHandler.Json("{\"status\":\"ok\"}"));

    [Fact]
    public async Task Shows_the_status_of_both_apis()
    {
        var handler = Ok();
        var vm = Model(handler);

        await vm.CheckCommand.ExecuteAsync(null);

        Assert.Equal(("ok", "ok"), (vm.FormApi, vm.AuthApi));
        Assert.Equal(["/api/health", "/api/auth/health"], handler.Paths);
    }

    [Fact]
    public async Task Says_which_api_is_not_reachable()
    {
        var vm = Model(new FakeHandler(r => r.RequestUri!.AbsolutePath == "/api/health"
            ? throw new HttpRequestException("Connection refused")
            : FakeHandler.Json("{\"status\":\"ok\"}")));

        await vm.CheckCommand.ExecuteAsync(null);

        Assert.Equal("Not reachable: Connection refused", vm.FormApi);
        Assert.Equal("ok", vm.AuthApi);
    }

    [Fact]
    public async Task An_error_answer_is_not_reachable()
    {
        var vm = Model(new FakeHandler(_ => FakeHandler.Json("{}", HttpStatusCode.ServiceUnavailable)));
        await vm.CheckCommand.ExecuteAsync(null);
        Assert.StartsWith("Not reachable", vm.FormApi);
    }

    [Fact]
    public async Task Starts_with_the_saved_server_and_saves_a_new_one()
    {
        var settings = new MemorySettings();
        settings.Values[HealthViewModel.ServerKey] = "http://192.0.2.1:4200";
        var vm = Model(Ok(), settings: settings);
        Assert.Equal("http://192.0.2.1:4200", vm.ServerText);

        vm.ServerText = "http://192.0.2.2:4200/forms";
        await vm.CheckCommand.ExecuteAsync(null);

        Assert.Equal("http://192.0.2.2:4200", settings.Values[HealthViewModel.ServerKey]);
    }

    [Fact]
    public async Task A_release_build_refuses_plain_http_and_calls_nothing()
    {
        var handler = Ok();
        var vm = Model(handler, Release);
        Assert.False(vm.CanEditServer);
        Assert.Equal("https://forms.example.com", vm.ServerText);

        vm.ServerText = "http://forms.example.com";
        await vm.CheckCommand.ExecuteAsync(null);

        Assert.Equal("Only https:// addresses are allowed in this build.", vm.Error);
        Assert.Empty(handler.Paths);
    }
}

public class LiveCheckTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Token = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static async Task<(HealthViewModel, FakeHandler)> Checked(Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var handler = new FakeHandler(r => r.RequestUri!.AbsolutePath.EndsWith("/health")
            ? FakeHandler.Json("{\"status\":\"ok\"}")
            : answer(r));
        var vm = new HealthViewModel(new Connections(new CookieJar(new MemoryStore()), _ => handler),
            new MemorySettings(), new BuildInfo("http://10.0.2.2:4200", true));
        await vm.CheckCommand.ExecuteAsync(null);
        return (vm, handler);
    }

    private static HttpResponseMessage Page(string items) =>
        FakeHandler.Json($"{{\"items\":[{items}],\"page\":1,\"pageSize\":1,\"total\":1}}");

    private static HttpResponseMessage Stream(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "text/event-stream") };

    [Fact]
    public async Task Shows_the_first_signal_of_an_open_public_form()
    {
        var (vm, handler) = await Checked(r => r.RequestUri!.AbsolutePath == "/api/public/forms"
            ? Page($"{{\"shareToken\":\"{Token}\",\"tenantId\":\"{Tenant}\",\"submittedAt\":null}}")
            : Stream("event: changed\ndata: {\"seq\":3,\"submitted\":false}\n\n"));

        await vm.CheckLiveCommand.ExecuteAsync(null);

        Assert.Equal("Live updates: seq 3", vm.LiveCheck);
        Assert.Contains("status=pending", handler.Paths.Single(p => p.StartsWith("/api/public/forms")));
        Assert.Contains($"/api/tenants/{Tenant}/forms/by-token/{Token}/commands/stream", handler.Paths);
    }

    [Fact]
    public async Task Says_when_there_is_no_open_form()
    {
        var (vm, _) = await Checked(_ => Page(""));
        await vm.CheckLiveCommand.ExecuteAsync(null);
        Assert.Equal("No open public form to listen to", vm.LiveCheck);
    }

    [Fact]
    public async Task Says_when_the_stream_fails()
    {
        var (vm, _) = await Checked(r => r.RequestUri!.AbsolutePath == "/api/public/forms"
            ? Page($"{{\"shareToken\":\"{Token}\",\"tenantId\":\"{Tenant}\"}}")
            : FakeHandler.Json("{}", HttpStatusCode.NotFound));
        await vm.CheckLiveCommand.ExecuteAsync(null);
        Assert.StartsWith("Live updates failed:", vm.LiveCheck);
    }

    [Fact]
    public async Task Needs_a_connection_first()
    {
        var vm = new HealthViewModel(new Connections(new CookieJar(new MemoryStore())), new MemorySettings(), new BuildInfo("", true));
        await vm.CheckLiveCommand.ExecuteAsync(null);
        Assert.Equal("Check the connection first", vm.LiveCheck);
    }
}
