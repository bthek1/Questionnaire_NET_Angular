using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.AuthApi;

[ApiController]
[Route("api/auth")]
[Tags("Auth")]
public sealed class AuthController : ControllerBase
{
    // Tells the login page whether to offer registration.
    [HttpGet("config")]
    [EndpointName("GetAuthConfig")]
    [AllowAnonymous]
    public Ok<AuthConfigDto> Config(IConfiguration config) =>
        TypedResults.Ok(new AuthConfigDto(config.GetValue<bool>(AuthSetup.AllowRegistration)));

    // Identity has no "who am I" and no logout endpoint.
    [HttpGet("me")]
    [EndpointName("GetCurrentUser")]
    [Authorize]
    public async Task<Results<Ok<UserDto>, UnauthorizedHttpResult>> Me(UserManager<AppUser> users, AuthDbContext db, IConfiguration config) =>
        await users.GetUserAsync(User) is { Email: { } email } user
            ? TypedResults.Ok(AuthEndpoints.ToDto(user, email, await db.Tenants.Where(x => x.Id == user.TenantId).Select(x => x.Name).SingleAsync(), User, config))
            : TypedResults.Unauthorized();

    // Open to everyone, so that a browser whose session already ended still loses its access cookie.
    [HttpPost("logout")]
    [EndpointName("Logout")]
    [AllowAnonymous]
    public async Task<NoContent> Logout(SignInManager<AppUser> signIn, IHostEnvironment env)
    {
        await signIn.SignOutAsync();
        HttpContext.Response.Cookies.Delete(AccessToken.Cookie, TokenController.CookieOptions(HttpContext, env));
        return TypedResults.NoContent();
    }
}
