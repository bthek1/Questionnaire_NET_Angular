using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using FormBuilder.FormApi.Api;

namespace FormBuilder.Tests;

// Reads the live route tables of both APIs, so a new endpoint is checked without editing this file.
// The fallback policy makes it private; it is public only if it is listed here.
public class EndpointAuthTests(PostgresFixture fx) : ApiTest(fx)
{
    // Respondents have no account: the share token is their only key.
    private static readonly string[] ShareToken =
    [
        "GET /api/tenants/{tenant:guid}/forms/by-token/{token:guid}",
        "GET /api/tenants/{tenant:guid}/forms/by-token/{token:guid}/prior-answers",
        "PATCH /api/tenants/{tenant:guid}/forms/by-token/{token:guid}/submit",
        "GET /api/tenants/{tenant:guid}/forms/by-token/{token:guid}/commands",
        "POST /api/tenants/{tenant:guid}/forms/by-token/{token:guid}/commands",
        "GET /api/tenants/{tenant:guid}/forms/by-token/{token:guid}/commands/stream",
        "PATCH /api/tenants/{tenant:guid}/forms/by-token/{token:guid}",
        "GET /api/tenants/{tenant:guid}/batteries/by-token/{token:guid}",
        "PATCH /api/tenants/{tenant:guid}/batteries/by-token/{token:guid}",
    ];

    // Issue #31: the respondent routes before Phase 3. They answer 410 to everyone, so a page
    // loaded before then reloads; they read nothing.
    private static readonly string[] Gone =
    [
        "GET /api/forms/{id:guid}/events",
        "GET /api/tenants/{tenant:guid}/forms/by-token/{token:guid}/events",
        "POST /api/tenants/{tenant:guid}/forms/by-token/{token:guid}/events",
        "GET /api/tenants/{tenant:guid}/forms/by-token/{token:guid}/events/stream",
    ];

    // The public page of a tenant: its forms and batteries without answers, the titles of the
    // types, and creating a form or battery. Never a DELETE, and never a write to a type.
    private static readonly string[] Visitor =
    [
        "GET /api/public/forms",
        "GET /api/public/forms/counts",
        "GET /api/public/batteries",
        "GET /api/public/form-types/options",
        "GET /api/public/offline",
        // Reads only.
        "POST /api/public/offline/content",
        "GET /api/public/battery-types/options",
        "GET /api/tenants/{tenant:guid}/forms",
        "GET /api/tenants/{tenant:guid}/forms/counts",
        "POST /api/tenants/{tenant:guid}/forms",
        "GET /api/tenants/{tenant:guid}/form-types/options",
        "GET /api/tenants/{tenant:guid}/batteries",
        "POST /api/tenants/{tenant:guid}/batteries",
        "GET /api/tenants/{tenant:guid}/battery-types/options",
        "GET /api/share-links/{token:guid}",
    ];

    private static readonly string[] SignedOutAuth =
    [
        "POST /api/auth/register",
        "POST /api/auth/login",
        "POST /api/auth/refresh",
        "GET /api/auth/confirmEmail",
        "POST /api/auth/resendConfirmationEmail",
        "POST /api/auth/forgotPassword",
        "POST /api/auth/resetPassword",
        "GET /api/auth/config",
        // Reads the session cookie itself, so that it can remove the access cookie when there is none.
        "POST /api/auth/token",
        "POST /api/auth/logout",
        // The public keys of the access tokens.
        "GET /api/auth/.well-known/openid-configuration",
        "GET /api/auth/.well-known/jwks",
    ];

    // The dev endpoints are mapped only in Development with Auth:DevMailbox on, as in tests.
    // Each API serves its own OpenAPI document, so that route is there twice.
    private static readonly string[] Other =
        ["GET /api/health", "GET /api/auth/health", "GET /openapi/{documentName}.json", "GET /openapi/{documentName}.json", "GET /api/auth/dev/mailbox/{email}", "GET /api/dev/broker"];

    [Fact]
    public void Only_the_listed_endpoints_allow_anonymous_callers()
    {
        var anonymous = Endpoints().Where(e => e.Anonymous).Select(e => e.Key).Order();

        Assert.Equal([.. ShareToken.Concat(Visitor).Concat(SignedOutAuth).Concat(Other).Concat(Gone).Order()], anonymous);
    }

    [Fact]
    public async Task Every_owner_endpoint_answers_401_without_a_session()
    {
        // Forms and batteries, and the account with its organisation.
        var owner = Endpoints().Where(e => !e.Anonymous).ToList();

        Assert.Equal(27, owner.Count(e => !e.Key.Contains("/api/auth/")));
        foreach (var e in owner)
        {
            var r = await Send(Anonymous, e.Method, e.Url);
            Assert.True(401 == (int)r.StatusCode, $"{e.Key} answered {(int)r.StatusCode}");
        }
    }

    [Fact]
    public async Task Share_token_endpoints_answer_without_a_session()
    {
        var shared = Endpoints().Where(e => ShareToken.Contains(e.Key)).ToList();

        Assert.Equal(9, shared.Count);
        foreach (var e in shared)
        {
            // Not found for a random token, which proves the handler ran.
            var r = await Send(Anonymous, e.Method, e.Url);
            Assert.True(404 == (int)r.StatusCode, $"{e.Key} answered {(int)r.StatusCode}");
        }
    }

    // Only there can the tenant come from the request.
    [Fact]
    public void An_endpoint_names_a_tenant_in_its_URL_exactly_when_it_is_public()
    {
        var named = Endpoints().Where(e => e.Key.Contains("{tenant")).Select(e => e.Key).Order();

        Assert.Equal(ShareToken.Concat(Visitor).Concat(Gone).Where(x => x.Contains("{tenant")).Order(), named);
        Assert.DoesNotContain(Endpoints(), e => !e.Anonymous && e.Key.Contains("tenants"));
    }

    // The middleware refuses it before the handler, so no endpoint can forget the check.
    [Fact]
    public async Task Every_endpoint_that_names_a_tenant_answers_404_for_an_unknown_one()
    {
        var named = Endpoints().Where(e => e.Key.Contains("{tenant")).ToList();

        Assert.Equal(19, named.Count);
        foreach (var client in new[] { Anonymous, Client })
        foreach (var e in named)
        {
            var url = e.Url.Replace(PostgresFixture.TenantId.ToString(), Guid.NewGuid().ToString());
            await AssertProblem(await Send(client, e.Method, url), 404, "Organisation not found.");
        }
    }

    [Fact]
    public async Task Owner_endpoints_answer_with_a_session()
    {
        var r = await Client.GetAsync("/api/form-types");
        Assert.Equal(200, (int)r.StatusCode);
    }

    [Fact]
    public async Task A_401_is_a_problem()
    {
        var r = await Anonymous.GetAsync("/api/form-types");

        Assert.Equal(401, (int)r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType?.MediaType);
    }

    // The fallback policy also covers requests that match no endpoint, so a
    // signed-out caller cannot probe which routes exist.
    [Fact]
    public async Task Unknown_routes_are_401_signed_out_and_404_signed_in()
    {
        Assert.Equal(401, (int)(await Anonymous.GetAsync("/api/nothing-here")).StatusCode);
        Assert.Equal(404, (int)(await Client.GetAsync("/api/nothing-here")).StatusCode);
    }

    // Endpoints are controller actions (issue #25). Only the OpenAPI document, health and the
    // Identity API, which has no controller version, stay Minimal APIs.
    [Fact]
    public void Only_infrastructure_routes_are_Minimal_APIs()
    {
        var minimal = new[] { Fx.Hosts.Auth.Services, Fx.Hosts.Form.Services }
            .SelectMany(services => services.GetRequiredService<EndpointDataSource>().Endpoints)
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is null)
            .SelectMany(e => e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Select(method => $"{method} {Routes.PathOf(e)}"))
            .Order();

        string[] infrastructure =
        [
            "GET /openapi/{documentName}.json", "GET /openapi/{documentName}.json", "GET /api/health", "GET /api/auth/health",
            "POST /api/auth/register", "POST /api/auth/login", "POST /api/auth/refresh", "GET /api/auth/confirmEmail",
            "POST /api/auth/resendConfirmationEmail", "POST /api/auth/forgotPassword", "POST /api/auth/resetPassword",
            "POST /api/auth/manage/2fa", "GET /api/auth/manage/info", "POST /api/auth/manage/info",
        ];
        Assert.Equal(infrastructure.Order(), minimal);
    }

    // UseCurrentTenant reads the action's parameters to answer 503 for a tenant without a
    // database. A TenantDbContext in a constructor would be made before that check.
    [Fact]
    public void Controllers_take_their_services_as_action_parameters()
    {
        var withConstructorServices = typeof(TenantRoutes).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && t.GetConstructors().Any(c => c.GetParameters().Length > 0))
            .Select(t => t.Name);

        Assert.Empty(withConstructorServices);
    }

    // A controller left out with Without<T>() answers as an unknown route.
    [Fact]
    public async Task Development_only_routes_do_not_exist_in_production()
    {
        await using var host = Fx.Hosts.WithWebHostBuilder(b => b.UseEnvironment("Production"));

        Assert.Equal(401, (int)(await host.CreateClient().GetAsync("/api/dev/broker")).StatusCode);
        Assert.Equal(404, (int)(await Fx.OwnerClient(host).GetAsync("/api/dev/broker")).StatusCode);
    }

    private List<(string Key, string Method, string Url, bool Anonymous)> Endpoints() =>
        new[] { Fx.Hosts.Auth.Services, Fx.Hosts.Form.Services }
            .SelectMany(services => services.GetRequiredService<EndpointDataSource>().Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(e => e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Select(method => (
                Key: $"{method} {Routes.PathOf(e)}",
                Method: method,
                Url: Routes.PathOf(e)
                    .Replace("{id:guid}", Guid.NewGuid().ToString())
                    .Replace("{tenant:guid}", PostgresFixture.TenantId.ToString())
                    .Replace("{token:guid}", Guid.NewGuid().ToString())
                    .Replace("{documentName}", "v1"),
                Anonymous: e.Metadata.GetMetadata<IAllowAnonymous>() is not null)))
            .ToList();

    private static Task<HttpResponseMessage> Send(HttpClient client, string method, string url)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (method is "POST" or "PATCH")
            request.Content = new StringContent("""{"commands": [], "title": "x"}""", System.Text.Encoding.UTF8, "application/json");
        return client.SendAsync(request);
    }
}
