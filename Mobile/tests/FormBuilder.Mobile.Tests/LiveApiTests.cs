using System.Net;
using System.Net.Http.Json;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Live;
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

    private sealed record Option(Guid Id, string Name);
    private sealed record Created(Guid Id, Guid ShareToken);
}
