using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Bridge;
using FormBuilder.Mobile.Core.Live;
using FormBuilder.Mobile.Core.Offline;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Tests;

// Runs only against running APIs: MOBILE_API_URL is FormApi (or the proxy origin), and
// MOBILE_AUTH_URL is AuthApi when it is not behind the same origin. Uses the e2e owner account.
public sealed class LiveApiFactAttribute : FactAttribute
{
    public LiveApiFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("MOBILE_API_URL") is null) Skip = "Set MOBILE_API_URL to run against a running API.";
    }
}

public class LiveApiTests
{
    private static readonly ServerAddress Server = ServerAddress.Parse(Environment.GetEnvironmentVariable("MOBILE_API_URL") ?? "http://localhost", true);
    private static readonly Uri? AuthOrigin = Environment.GetEnvironmentVariable("MOBILE_AUTH_URL") is { } a ? new Uri(a) : null;

    // As the dev proxy: /api/auth to AuthApi, the rest of /api to FormApi.
    private sealed class AuthRoute(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (AuthOrigin is not null && request.RequestUri!.AbsolutePath.StartsWith("/api/auth"))
                request.RequestUri = new UriBuilder(request.RequestUri) { Host = AuthOrigin.Host, Port = AuthOrigin.Port }.Uri;
            return base.SendAsync(request, cancel);
        }
    }

    private static ApiConnection Connect(CookieJar jar) =>
        new(Server, jar, c => new AuthRoute(new SocketsHttpHandler { CookieContainer = c, UseCookies = true }));

    [LiveApiFact]
    public async Task A_visitor_reads_one_page_of_the_public_forms()
    {
        var api = Connect(new CookieJar(new MemoryStore()));
        var page = await api.Form.Api.Public.Forms.GetAsync(c => c.QueryParameters.PageSize = 5);
        Assert.Equal(1, page!.Page);
        Assert.InRange(page.Items!.Count, 0, 5);
        Assert.All(page.Items, f => Assert.NotNull(f.TenantId));
    }

    // The goal of issue #32, phase 2: every form of the manifest opens without the server, with what
    // the server itself answers for it.
    [LiveApiFact]
    public async Task After_one_download_every_open_public_form_is_on_the_phone()
    {
        var folder = Directory.CreateTempSubdirectory("live-").FullName;
        try
        {
            var log = new List<string>();
            using var store = new OfflineStore(Path.Combine(folder, "offline.db"), new MemoryStore(), log.Add);
            var connections = new Connections(new CookieJar(new MemoryStore()), c => new AuthRoute(new SocketsHttpHandler { CookieContainer = c, UseCookies = true }));
            var api = connections.Use(Server);
            Assert.True(await new Downloader(connections, new MemorySettings(), new BuildInfo(Server.ToString(), true), store, log.Add).RunAsync(), string.Join('\n', log));

            var manifest = (await api.Http.GetFromJsonAsync<OfflineManifest>("/api/public/offline"))!;
            Assert.NotEmpty(manifest.Forms);
            foreach (var form in manifest.Forms)
            {
                var link = new ShareLink(form.TenantId, form.Token);
                var path = $"/api/tenants/{link.Tenant}/forms/by-token/{link.Token}";
                var opened = await store.SavedFormAsync(Server.Origin, link);
                Assert.True(opened is not null, $"{form}: {string.Join('\n', log)}");
                var saved = JsonDocument.Parse(opened).RootElement;
                var asked = await api.Http.GetFromJsonAsync<JsonElement>(path);
                Assert.True(JsonElement.DeepEquals(asked.GetProperty("formType").GetProperty("formJson"), saved.GetProperty("formType").GetProperty("formJson")));
                Assert.Equal(asked.GetProperty("name").GetString(), saved.GetProperty("name").GetString());
                Assert.True(JsonElement.DeepEquals(await api.Http.GetFromJsonAsync<JsonElement>(path + "/commands"),
                    JsonDocument.Parse((await store.SavedCommandsAsync(Server.Origin, link))!).RootElement));
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [LiveApiFact]
    public async Task An_unknown_old_link_is_not_found_and_opens_nothing()
    {
        var connections = new Connections(new CookieJar(new MemoryStore()), c => new AuthRoute(new SocketsHttpHandler { CookieContainer = c, UseCookies = true }));
        connections.Use(Server);
        var navigator = new FakeNavigator();
        var vm = new FormBuilder.Mobile.Core.Links.OpenLinkViewModel(connections, new MemorySettings(), new BuildInfo(Server.ToString(), true), navigator)
        {
            Text = $"/take/{Guid.NewGuid()}",
        };

        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Equal("Form not found.", vm.Error);
        Assert.Empty(navigator.Opened);
    }

    [LiveApiFact]
    public async Task Stays_signed_in_after_a_restart_and_hears_a_form_change()
    {
        var store = new MemoryStore();
        var jar = new CookieJar(store);
        var api = Connect(jar);
        await api.Auth.Api.Auth.Login.PostAsync(new() { Email = "e2e-owner@example.com", Password = "e2e owner password" },
            c => c.QueryParameters.UseCookies = true);
        var first = await api.Auth.Api.Auth.Token.PostAsync();
        Assert.Equal("e2e-owner@example.com", first!.User!.Email);

        // A new process: only what the store kept.
        var restartedJar = new CookieJar(store);
        await restartedJar.LoadAsync();
        var restarted = Connect(restartedJar);
        var renewed = await restarted.Auth.Api.Auth.Token.PostAsync();
        Assert.Equal(first.User.Id, renewed!.User!.Id);
        var tenant = renewed.User.TenantId!.Value;

        // A form to listen to, removed at the end. The type is any of the owner's.
        var types = await restarted.Http.GetFromJsonAsync<List<Option>>("/api/form-types/options");
        Assert.NotEmpty(types!);
        var created = await restarted.Http.PostAsJsonAsync("/api/forms", new { formTypeId = types![0].Id, name = $"mobile-it-{Guid.NewGuid():N}" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var form = (await created.Content.ReadFromJsonAsync<Created>())!;
        try
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await using var signals = FormSignals.ReadAsync(restarted.Http, FormSignals.StreamPath(tenant, form.ShareToken), stop.Token).GetAsyncEnumerator(stop.Token);
            Assert.True(await signals.MoveNextAsync());
            Assert.Equal(new FormSignal(-1, false), signals.Current);
        }
        finally
        {
            await restarted.Http.DeleteAsync($"/api/forms/{form.Id}");
        }
    }

    [LiveApiFact]
    public async Task Renews_a_refused_token_and_keeps_private_forms_inside_their_organisation()
    {
        var jar = new CookieJar(new MemoryStore());
        var owner = Connect(jar);
        Assert.NotNull(await owner.Session.LoginAsync("e2e-owner@example.com", "e2e owner password"));
        var title = $"mobile-it-{Guid.NewGuid():N}";
        var type = (await (await owner.Http.PostAsJsonAsync("/api/form-types", new { title, formJson = new { pages = Array.Empty<object>() }, isPublic = false })).Content.ReadFromJsonAsync<Created>())!;
        try
        {
            var form = (await (await owner.Http.PostAsJsonAsync("/api/forms", new { formTypeId = type.Id, name = title })).Content.ReadFromJsonAsync<Created>())!;
            var link = $"/api/tenants/{owner.Session.User!.TenantId}/forms/by-token/{form.ShareToken}";

            jar.Container.GetAllCookies().Single(c => c.Name == "access").Value = "refused";
            var own = await owner.Form.Api.Forms.GetAsync(c => c.QueryParameters.Search = title);
            Assert.Equal((title, false), (own!.Items!.Single().Name, own.Items!.Single().FormType!.IsPublic));
            Assert.Equal(HttpStatusCode.OK, (await owner.Http.GetAsync(link)).StatusCode);

            var visitor = Connect(new CookieJar(new MemoryStore()));
            Assert.Equal(HttpStatusCode.NotFound, (await visitor.Http.GetAsync(link)).StatusCode);
            var other = Connect(new CookieJar(new MemoryStore()));
            Assert.NotNull(await other.Session.LoginAsync("mobile-check@example.com", "mobile check password"));
            Assert.Equal(HttpStatusCode.NotFound, (await other.Http.GetAsync(link)).StatusCode);

            await owner.Session.LogoutAsync();
            Assert.Equal(HttpStatusCode.NotFound, (await owner.Http.GetAsync(link)).StatusCode);
        }
        finally
        {
            await owner.Session.LoginAsync("e2e-owner@example.com", "e2e owner password");
            await owner.Http.DeleteAsync($"/api/form-types/{type.Id}");
        }
    }

    [LiveApiFact]
    public async Task The_bridge_passes_a_survey_page_through_to_the_api()
    {
        var api = Connect(new CookieJar(new MemoryStore()));
        await api.Auth.Api.Auth.Login.PostAsync(new() { Email = "e2e-owner@example.com", Password = "e2e owner password" },
            c => c.QueryParameters.UseCookies = true);
        var tenant = (await api.Auth.Api.Auth.Token.PostAsync())!.User!.TenantId!.Value;
        var types = await api.Http.GetFromJsonAsync<List<Option>>("/api/form-types/options");
        var created = await api.Http.PostAsJsonAsync("/api/forms", new { formTypeId = types![0].Id, name = $"mobile-it-{Guid.NewGuid():N}" });
        var form = (await created.Content.ReadFromJsonAsync<Created>())!;
        var sent = new List<JsonElement>();
        using var bridge = new SurveyBridge(api, new ShareLink(tenant, form.ShareToken), m => { lock (sent) sent.Add(JsonDocument.Parse(m).RootElement); });
        var path = $"/api/tenants/{tenant}/forms/by-token/{form.ShareToken}";
        int Status(int id) { lock (sent) return sent.Single(m => m.TryGetProperty("status", out _) && m.GetProperty("id").GetInt32() == id).GetProperty("status").GetInt32(); }
        try
        {
            await bridge.HandleAsync($$"""{"type":"stream-open","id":1,"url":"{{path}}/commands/stream"}""");
            await bridge.HandleAsync($$"""{"type":"http","id":2,"method":"GET","url":"{{path}}"}""");
            await bridge.HandleAsync($$"""{"type":"http","id":3,"method":"GET","url":"{{path}}/prior-answers"}""");
            var start = JsonSerializer.Serialize(new { commands = new[] { new { seq = 0, command = "StartForm", at = DateTimeOffset.UtcNow, payload = new { data = new { }, pageNo = 0, formHash = "x" } } } });
            await bridge.HandleAsync(JsonSerializer.Serialize(new { type = "http", id = 4, method = "POST", url = path + "/commands", body = start }));
            await bridge.HandleAsync($$"""{"type":"http","id":5,"method":"GET","url":"{{path}}/commands?after=-1"}""");
            await bridge.HandleAsync($$"""{"type":"http","id":6,"method":"GET","url":"/api/forms/{{form.Id}}"}""");

            Assert.Equal((200, 200, 204, 200, 403), (Status(2), Status(3), Status(4), Status(5), Status(6)));
            string body5;
            lock (sent) body5 = sent.Single(m => m.TryGetProperty("status", out _) && m.GetProperty("id").GetInt32() == 5).GetProperty("body").GetString()!;
            Assert.Contains("\"StartForm\"", body5);
            // The stream says -1 at once, then 0 once the start is stored.
            for (var i = 0; i < 100 && !HasSignal(0); i++) await Task.Delay(100);
            Assert.True(HasSignal(0));
        }
        finally
        {
            await api.Http.DeleteAsync($"/api/forms/{form.Id}");
        }

        bool HasSignal(int seq)
        {
            lock (sent) return sent.Any(m => m.GetProperty("type").GetString() == "signal" && m.GetProperty("seq").GetInt32() == seq);
        }
    }

    [LiveApiFact]
    public async Task A_battery_moves_to_the_next_form_after_each_submit()
    {
        var api = Connect(new CookieJar(new MemoryStore()));
        await api.Auth.Api.Auth.Login.PostAsync(new() { Email = "e2e-owner@example.com", Password = "e2e owner password" },
            c => c.QueryParameters.UseCookies = true);
        var tenant = (await api.Auth.Api.Auth.Token.PostAsync())!.User!.TenantId!.Value;
        var title = $"mobile-it-{Guid.NewGuid():N}";
        var types = new List<Guid>();
        Guid? type = null, battery = null;
        async Task<Created> Create(string path, object body)
        {
            var response = await api.Http.PostAsJsonAsync(path, body);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<Created>())!;
        }
        try
        {
            foreach (var n in new[] { "A", "B" })
                types.Add((await Create("/api/form-types", new { title = $"{title} {n}", formJson = new { pages = Array.Empty<object>() }, isPublic = true })).Id);
            type = (await Create("/api/battery-types", new { title, formTypeIds = types })).Id;
            var created = await Create("/api/batteries", new { batteryTypeId = type, name = title });
            battery = created.Id;

            // A visitor: only the link, no session.
            var connections = new Connections(new CookieJar(new MemoryStore()), c => new AuthRoute(new SocketsHttpHandler { CookieContainer = c, UseCookies = true }));
            var vm = new FormBuilder.Mobile.Core.Batteries.BatteryViewModel(connections, new MemorySettings(), new BuildInfo(Server.ToString(), true), new FakeNavigator());
            await vm.OpenAsync(new ShareLink(tenant, created.ShareToken));
            Assert.Equal((title, "Survey 1 of 2", $"{title} A"), (vm.Title, vm.Progress, vm.SlotName));
            foreach (var expected in new[] { "Survey 2 of 2", null })
            {
                var submit = await api.Http.PatchAsJsonAsync($"/api/tenants/{tenant}/forms/by-token/{vm.Slot!.Token}/submit", new { answers = new { }, metrics = new { } });
                Assert.True(submit.IsSuccessStatusCode);
                await vm.LoadCommand.ExecuteAsync(null);
                Assert.Equal(expected is null, vm.IsDone);
                if (expected is not null) Assert.Equal(expected, vm.Progress);
            }
        }
        finally
        {
            if (battery is not null) await api.Http.DeleteAsync($"/api/batteries/{battery}");
            if (type is not null) await api.Http.DeleteAsync($"/api/battery-types/{type}");
            foreach (var id in types) await api.Http.DeleteAsync($"/api/form-types/{id}");
        }
    }

    private sealed record Option(Guid Id, string Name);
    private sealed record Created(Guid Id, Guid ShareToken);
}
