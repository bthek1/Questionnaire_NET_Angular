using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Api;
using FormBuilder.Api.Data;
using FormBuilder.Api.Messaging;

namespace FormBuilder.Api.Auth;

// CanSeeBroker: show the link to the RabbitMQ page.
public record UserDto(Guid Id, string Email, Guid TenantId, string TenantName, bool CanSeeBroker);

public record AuthConfigDto(bool AllowRegistration);

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth").WithTags("Auth");

        if (DevMailbox.Enabled(app.ServiceProvider.GetRequiredService<IHostEnvironment>(), app.ServiceProvider.GetRequiredService<IConfiguration>()))
            DevMailbox.MapDevMailbox(app);

        var identity = g.MapIdentityApi<AppUser>();
        identity.AddEndpointFilter(RestrictIdentityApi);
        identity.Finally(ConfigureIdentityEndpoint);

        // Tells the login page whether to offer registration.
        g.MapGet("config", (IConfiguration config) => new AuthConfigDto(config.GetValue<bool>(AuthSetup.AllowRegistration)))
            .AllowAnonymous()
            .WithName("GetAuthConfig");

        // Identity has no "who am I" and no logout endpoint.
        g.MapGet("me", async Task<Results<Ok<UserDto>, UnauthorizedHttpResult>> (ClaimsPrincipal principal, UserManager<AppUser> users, CatalogDbContext db, BrokerInfo broker) =>
            await users.GetUserAsync(principal) is { Email: { } email } user
                ? TypedResults.Ok(new UserDto(user.Id, email, user.TenantId,
                    await db.Tenants.Where(x => x.Id == user.TenantId).Select(x => x.Name).SingleAsync(),
                    broker.Configured && broker.Allows(user)))
                : TypedResults.Unauthorized())
            .RequireAuthorization()
            .WithName("GetCurrentUser");

        g.MapPost("logout", async Task<NoContent> (SignInManager<AppUser> signIn) =>
        {
            await signIn.SignOutAsync();
            return TypedResults.NoContent();
        })
            .RequireAuthorization()
            .WithName("Logout");
    }

    // Identity names only confirmEmail, and its link generator looks the endpoint
    // up by that name, so it keeps it. The rest get operation ids here, because
    // the OpenAPI document and the generated frontend types need one.
    private static readonly Dictionary<string, string> IdentityNames = new()
    {
        ["POST /api/auth/register"] = "Register",
        ["POST /api/auth/login"] = "Login",
        ["POST /api/auth/refresh"] = "RefreshToken",
        ["POST /api/auth/resendConfirmationEmail"] = "ResendConfirmationEmail",
        ["POST /api/auth/forgotPassword"] = "ForgotPassword",
        ["POST /api/auth/resetPassword"] = "ResetPassword",
        ["POST /api/auth/manage/2fa"] = "ManageTwoFactor",
        ["GET /api/auth/manage/info"] = "GetAccountInfo",
        ["POST /api/auth/manage/info"] = "UpdateAccountInfo",
    };

    private static void ConfigureIdentityEndpoint(EndpointBuilder b)
    {
        // Identity marks manage/* with Authorize. The rest (register, login, reset,
        // ...) must work signed out, and the fallback policy would block them.
        if (!b.Metadata.OfType<IAuthorizeData>().Any()) b.Metadata.Add(new AllowAnonymousAttribute());

        if (b.Metadata.OfType<IEndpointNameMetadata>().Any()) return;
        var method = b.Metadata.OfType<IHttpMethodMetadata>().Single().HttpMethods.Single();
        var key = $"{method} {((RouteEndpointBuilder)b).RoutePattern.RawText}";
        // A new Identity version may add an endpoint. Fail at startup, not with a nameless operation.
        var name = IdentityNames.GetValueOrDefault(key)
            ?? throw new InvalidOperationException($"Add the Identity endpoint '{key}' to AuthEndpoints.IdentityNames.");
        b.Metadata.Add(new EndpointNameMetadata(name));
    }

    // The SPA uses the cookie only. A login without useCookies would hand out a
    // bearer token that JavaScript can read, so it is refused.
    private static async ValueTask<object?> RestrictIdentityApi(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var http = ctx.HttpContext;
        switch ((http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText)
        {
            case "/api/auth/register" when !http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>(AuthSetup.AllowRegistration):
                return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: "Registration is turned off.");
            case "/api/auth/register":
                var registered = await next(ctx);
                http.RequestServices.GetRequiredService<TenantProvisioner>().Wake();
                return registered;
            case "/api/auth/login" when !IsTrue(http.Request.Query["useCookies"]) && !IsTrue(http.Request.Query["useSessionCookies"]):
                return ApiResults.BadRequest("Log in with useCookies=true. Bearer tokens are turned off.");
            default:
                return await next(ctx);
        }
    }

    private static bool IsTrue(string? value) => bool.TryParse(value, out var b) && b;
}
