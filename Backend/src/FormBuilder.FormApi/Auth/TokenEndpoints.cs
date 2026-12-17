using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;

namespace FormBuilder.FormApi.Auth;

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

public static class TokenEndpoints
{
    public static void MapTokenEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup(AccessToken.AuthPrefix).WithTags("Auth");

        // The session cookie only reaches /api/auth. This turns it into an access token for the rest.
        g.MapPost("token", async Task<Results<Ok<TokenDto>, ProblemHttpResult>> (HttpContext http, SignInManager<AppUser> signIn,
            AuthDbContext db, SigningKeys keys, TimeProvider time, IConfiguration config, IHostEnvironment env, CancellationToken ct) =>
        {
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
        })
            .AllowAnonymous()
            .WithName("RenewToken");

        // For the JwtBearer handler of a form API in another process. Not for the app.
        g.MapGet(".well-known/openid-configuration", (HttpContext http) =>
            TypedResults.Ok(Discovery($"{http.Request.Scheme}://{http.Request.Host}")))
            .AllowAnonymous()
            .ExcludeFromDescription();

        g.MapGet(".well-known/jwks", async (SigningKeys keys, CancellationToken ct) => TypedResults.Ok(await JwksAsync(keys, ct)))
            .AllowAnonymous()
            .ExcludeFromDescription();
    }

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

// Hands the JwtBearer handler the documents of /api/auth/.well-known without HTTP, while the auth
// side and the form side run in one process. Same documents as the endpoints.
public sealed class LocalKeyDocuments(IServiceScopeFactory scopes) : IDocumentRetriever
{
    public async Task<string> GetDocumentAsync(string address, CancellationToken cancel)
    {
        var uri = new Uri(address);
        if (uri.AbsolutePath == AccessToken.DiscoveryPath) return JsonSerializer.Serialize(TokenEndpoints.Discovery(uri.GetLeftPart(UriPartial.Authority)));
        if (uri.AbsolutePath != AccessToken.KeysPath) throw new ArgumentException($"No key document at {address}.", nameof(address));
        await using var scope = scopes.CreateAsyncScope();
        return JsonSerializer.Serialize(await TokenEndpoints.JwksAsync(scope.ServiceProvider.GetRequiredService<SigningKeys>(), cancel));
    }
}
