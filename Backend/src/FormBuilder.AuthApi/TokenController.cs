using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace FormBuilder.AuthApi;

// ExpiresAt: when the token in the `access` cookie expires. The app renews it a minute before.
public record TokenDto(UserDto User, DateTimeOffset ExpiresAt);

// Only what the JwtBearer handler reads from an OpenID Connect discovery document.
public record DiscoveryDto(
    [property: JsonPropertyName("issuer")] string Issuer,
    [property: JsonPropertyName("jwks_uri")] string JwksUri,
    [property: JsonPropertyName("id_token_signing_alg_values_supported")] string[] Algorithms);

public record JwkDto(
    [property: JsonPropertyName("kty")] string Kty,
    [property: JsonPropertyName("use")] string Use,
    [property: JsonPropertyName("alg")] string Alg,
    [property: JsonPropertyName("kid")] string Kid,
    [property: JsonPropertyName("crv")] string Crv,
    [property: JsonPropertyName("x")] string X,
    [property: JsonPropertyName("y")] string Y);

public record JwksDto([property: JsonPropertyName("keys")] List<JwkDto> Keys);

[ApiController]
[Route("api/auth")]
[Tags("Auth")]
[AllowAnonymous]
public sealed class TokenController : ControllerBase
{
    // The session cookie only reaches /api/auth. This turns it into an access token for the rest.
    [HttpPost("token")]
    [EndpointName("RenewToken")]
    public async Task<Results<Ok<TokenDto>, ProblemHttpResult>> Renew(SignInManager<AppUser> signIn,
        AuthDbContext db, SigningKeys keys, TimeProvider time, IConfiguration config, IHostEnvironment env, CancellationToken ct)
    {
        var http = HttpContext;
        var session = await http.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        // Every renewal checks the security stamp, so a changed password ends the other
        // sessions within one token lifetime.
        if (!session.Succeeded || await signIn.ValidateSecurityStampAsync(session.Principal) is not { Email: { } email } user)
        {
            // Else the expired token would keep the browser from reading public pages as a visitor.
            http.Response.Cookies.Delete(AccessToken.Cookie, CookieOptions(http, env));
            return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, detail: "Your session has ended. Sign in again.");
        }

        var principal = await signIn.CreateUserPrincipalAsync(user);
        var now = time.GetUtcNow();
        var expires = now + AccessToken.Lifetime;
        var permissions = principal.FindAll(AppClaims.Permission).Select(c => c.Value).ToArray();
        var claims = new Dictionary<string, object>
        {
            [AccessToken.UserId] = user.Id.ToString(),
            [AppClaims.Tenant] = user.TenantId.ToString(),
        };
        if (permissions.Length > 0) claims[AppClaims.Permission] = permissions;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = AccessToken.Issuer,
            Audience = AccessToken.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Claims = claims,
            SigningCredentials = await keys.SignerAsync(ct),
        });
        http.Response.Cookies.Append(AccessToken.Cookie, token, CookieOptions(http, env));

        var tenantName = await db.Tenants.Where(x => x.Id == user.TenantId).Select(x => x.Name).SingleAsync(ct);
        return TypedResults.Ok(new TokenDto(AuthEndpoints.ToDto(user, email, tenantName, principal, config), expires));
    }

    // For the JwtBearer handler of a form API in another process. Not for the app.
    [HttpGet(AccessToken.DiscoveryPath)]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Ok<DiscoveryDto> OpenIdConfiguration() =>
        TypedResults.Ok(Discovery($"{Request.Scheme}://{Request.Host}"));

    [HttpGet(AccessToken.KeysPath)]
    [ApiExplorerSettings(IgnoreApi = true)]
    public async Task<Ok<JwksDto>> Jwks(SigningKeys keys, CancellationToken ct) => TypedResults.Ok(await JwksAsync(keys, ct));

    // Logout deletes it with the same path, or the browser keeps it.
    public static CookieOptions CookieOptions(HttpContext http, IHostEnvironment env) => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Path = AccessToken.CookiePath,
        // Development serves the API and the dev proxy over plain http://localhost, as for the session.
        Secure = !env.IsDevelopment() || http.Request.IsHttps,
        MaxAge = AccessToken.CookieLifetime,
    };

    public static DiscoveryDto Discovery(string origin) =>
        new(AccessToken.Issuer, origin + AccessToken.KeysPath, [AccessToken.Algorithm]);

    public static async Task<JwksDto> JwksAsync(SigningKeys keys, CancellationToken ct) =>
        new([.. (await keys.PublishedAsync(ct)).Select(Jwk)]);

    private static JwkDto Jwk(SigningKey key)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key.PublicKey), out _);
        var q = ecdsa.ExportParameters(false).Q;
        return new("EC", "sig", AccessToken.Algorithm, key.Id, "P-256", Base64UrlEncoder.Encode(q.X), Base64UrlEncoder.Encode(q.Y));
    }
}
