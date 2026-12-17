using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.FormApi.Auth;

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
        g.MapGet("me", async Task<Results<Ok<UserDto>, UnauthorizedHttpResult>> (ClaimsPrincipal principal, UserManager<AppUser> users, AuthDbContext db, IConfiguration config) =>
            await users.GetUserAsync(principal) is { Email: { } email } user
                ? TypedResults.Ok(ToDto(user, email, await db.Tenants.Where(x => x.Id == user.TenantId).Select(x => x.Name).SingleAsync(), principal, config))
                : TypedResults.Unauthorized())
            .RequireAuthorization()
            .WithName("GetCurrentUser");

        // Open to everyone, so that a browser whose session already ended still loses its access cookie.
        g.MapPost("logout", async Task<NoContent> (HttpContext http, SignInManager<AppUser> signIn, IHostEnvironment env) =>
        {
            await signIn.SignOutAsync();
            http.Response.Cookies.Delete(AccessToken.Cookie, TokenEndpoints.CookieOptions(http, env));
            return TypedResults.NoContent();
        })
            .AllowAnonymous()
            .WithName("Logout");

        app.MapTokenEndpoints();
    }

    public static UserDto ToDto(AppUser user, string email, string tenantName, ClaimsPrincipal principal, IConfiguration config) =>
        new(user.Id, email, user.TenantId, tenantName, !string.IsNullOrEmpty(config["RABBITMQ_URL"]) && principal.May(AppClaims.ReadBroker));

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
            case "/api/auth/login" when !IsTrue(http.Request.Query["useCookies"]) && !IsTrue(http.Request.Query["useSessionCookies"]):
                return ApiResults.BadRequest("Log in with useCookies=true. Bearer tokens are turned off.");
            // A new password changes the security stamp, which would end this session at its next
            // token renewal too. Only the other sessions should end.
            case "/api/auth/manage/info" when HttpMethods.IsPost(http.Request.Method):
                var result = await next(ctx);
                if ((result is INestedHttpResult nested ? nested.Result : result) is IStatusCodeHttpResult { StatusCode: StatusCodes.Status200OK }
                    && await http.RequestServices.GetRequiredService<UserManager<AppUser>>().GetUserAsync(http.User) is { } user)
                    await http.RequestServices.GetRequiredService<SignInManager<AppUser>>().RefreshSignInAsync(user);
                return result;
            default:
                return await next(ctx);
        }
    }

    private static bool IsTrue(string? value) => bool.TryParse(value, out var b) && b;
}
