using System.Net;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Session;
using FormBuilder.Mobile.Core.ViewModels;

namespace FormBuilder.Mobile.Tests;

public class HealthViewModelTests
{
    private sealed class MemorySettings : ISettings
    {
        public Dictionary<string, string> Values { get; } = [];
        public string? Get(string key) => Values.GetValueOrDefault(key);
        public void Set(string key, string value) => Values[key] = value;
    }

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
