using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using FormBuilder.FormApi.Auth;
using FormBuilder.FormApi.Data;

namespace FormBuilder.Tests;

// The session cookie reaches only /api/auth. The form endpoints know the user from a short access
// token that the auth side signs (issue #23, Phase 3).
public class AccessTokenTests(PostgresFixture fx) : ApiTest(fx)
{
    private static readonly string[] Owner = ["/api/form-types", "/api/forms", "/api/battery-types"];

    // The owner's form endpoints and a public one: a bad token is refused on both.
    private static IEnumerable<string> Probes => [.. Owner, $"{Public}/forms", "/api/public/forms", "/api/health"];

    private async Task<SigningCredentials> Signer()
    {
        using var scope = Fx.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<SigningKeys>().SignerAsync();
    }

    private static string Token(SigningCredentials key, DateTimeOffset? issued = null, string audience = AccessToken.Audience, string issuer = AccessToken.Issuer)
    {
        var at = issued ?? DateTimeOffset.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = at.UtcDateTime,
            NotBefore = at.UtcDateTime,
            Expires = (at + AccessToken.Lifetime).UtcDateTime,
            Claims = new Dictionary<string, object>
            {
                ["sub"] = PostgresFixture.OwnerId.ToString(),
                [AppClaims.Tenant] = PostgresFixture.TenantId.ToString(),
            },
            SigningCredentials = key,
        });
    }

    private HttpClient WithCookies(string cookies, WebApplicationFactory<Program>? host = null)
    {
        var client = (host ?? Fx.Factory).CreateClient(new() { HandleCookies = false });
        client.DefaultRequestHeaders.Add("Cookie", cookies);
        return client;
    }

    private static string? SetCookie(HttpResponseMessage r, string name) =>
        r.Headers.TryGetValues("Set-Cookie", out var all) ? all.SingleOrDefault(c => c.StartsWith(name + "=")) : null;

    private static async Task AssertExpired(HttpResponseMessage r, string url)
    {
        Assert.True(401 == (int)r.StatusCode, $"{url} answered {(int)r.StatusCode}");
        Assert.Equal(AccessToken.ExpiredType, (string?)(await Body(r))["type"]);
    }

    [Fact]
    public async Task A_valid_token_signs_in_on_the_form_side()
    {
        var client = WithCookies($"access={Token(await Signer())}");

        foreach (var url in Owner) Assert.Equal(200, (int)(await client.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task An_expired_forged_or_foreign_token_is_a_401_on_every_form_endpoint_public_ones_included()
    {
        var key = await Signer();
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var wrongKey = new SigningCredentials(new ECDsaSecurityKey(other) { KeyId = key.Key.KeyId }, SecurityAlgorithms.EcdsaSha256);
        var unsigned = Token(key).Split('.') is [_, var payload, _]
            ? $"{Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""")}.{payload}."
            : throw new InvalidOperationException();
        var hmac = new SigningCredentials(new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)) { KeyId = key.Key.KeyId }, SecurityAlgorithms.HmacSha256);

        string[] tokens =
        [
            Token(key, DateTimeOffset.UtcNow - AccessToken.Lifetime - TimeSpan.FromSeconds(1)),
            Token(key, DateTimeOffset.UtcNow + TimeSpan.FromMinutes(1)),
            Token(wrongKey),
            Token(key, audience: "someone-else"),
            Token(key, issuer: "someone-else"),
            unsigned,
            Token(hmac),
            "not-a-token",
        ];
        foreach (var token in tokens)
        foreach (var url in Probes)
            await AssertExpired(await WithCookies($"access={token}").GetAsync(url), url);
    }

    [Fact]
    public async Task An_owner_whose_token_expired_gets_401_for_a_private_form_not_404()
    {
        var type = NewType("Private");
        type.IsPublic = false;
        await Seed(type);
        var form = await Seed(new Form { FormTypeId = type.Id, Name = "Own" });
        var url = $"{Public}/forms/by-token/{form.ShareToken}";
        var key = await Signer();

        await AssertExpired(await WithCookies($"access={Token(key, DateTimeOffset.UtcNow - TimeSpan.FromMinutes(6))}").GetAsync(url), url);
        Assert.Equal(200, (int)(await WithCookies($"access={Token(key)}").GetAsync(url)).StatusCode);
        Assert.Equal(404, (int)(await Anonymous.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task No_form_endpoint_accepts_the_session_cookie_or_a_bearer_header()
    {
        var session = WithCookies(Fx.OwnerCookie);
        var bearer = Fx.Factory.CreateClient();
        bearer.DefaultRequestHeaders.Authorization = new("Bearer", Token(await Signer()));

        foreach (var client in new[] { session, bearer })
        {
            foreach (var url in Owner)
            {
                var r = await client.GetAsync(url);
                Assert.Equal(401, (int)r.StatusCode);
                Assert.NotEqual(AccessToken.ExpiredType, (string?)(await Body(r))["type"]);
            }
            Assert.Equal(200, (int)(await client.GetAsync($"{Public}/forms")).StatusCode);
        }
        Assert.Equal(200, (int)(await session.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task The_session_cookie_is_only_for_the_auth_side()
    {
        Assert.StartsWith("session=", Fx.OwnerCookie);
        var login = await LogIn(Fx.Factory.CreateClient(new() { HandleCookies = false }), PostgresFixture.OwnerEmail);

        var cookie = SetCookie(login, "session")!.ToLowerInvariant();
        Assert.Contains("path=/api/auth", cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=strict", cookie);
    }

    [Fact]
    public async Task The_token_endpoint_sets_a_short_token_in_a_long_cookie_without_the_email()
    {
        var before = DateTimeOffset.UtcNow;
        var r = await WithCookies(Fx.OwnerCookie).PostAsync("/api/auth/token", null);

        Assert.Equal(200, (int)r.StatusCode);
        var body = await Body(r);
        Assert.Equal(PostgresFixture.OwnerEmail, (string?)body["user"]!["email"]);
        Assert.Equal(PostgresFixture.TenantId, (Guid)body["user"]!["tenantId"]!);
        var expires = (DateTimeOffset)body["expiresAt"]!;
        Assert.InRange(expires, before + AccessToken.Lifetime - TimeSpan.FromSeconds(1), DateTimeOffset.UtcNow + AccessToken.Lifetime);

        var cookie = SetCookie(r, AccessToken.Cookie)!;
        Assert.Contains("max-age=1209600", cookie);
        Assert.Contains("path=/api;", cookie + ";");
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=strict", cookie);

        var token = new JsonWebToken(cookie.Split(';')[0]["access=".Length..]);
        Assert.Equal((AccessToken.Algorithm, AccessToken.Issuer), (token.Alg, token.Issuer));
        Assert.Equal([AccessToken.Audience], token.Audiences);
        Assert.Equal(AccessToken.Lifetime, token.ValidTo - token.IssuedAt);
        Assert.Equal(PostgresFixture.OwnerId.ToString(), token.Subject);
        Assert.Equal(PostgresFixture.TenantId.ToString(), token.GetPayloadValue<string>(AppClaims.Tenant));
        Assert.DoesNotContain(PostgresFixture.OwnerEmail, Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(token.EncodedPayload)));
    }

    [Fact]
    public async Task Without_a_session_the_token_endpoint_answers_401_and_removes_the_access_cookie()
    {
        var r = await WithCookies($"access={Token(await Signer())}").PostAsync("/api/auth/token", null);

        await AssertProblem(r, 401, "Your session has ended. Sign in again.");
        Assert.Contains("expires=Thu, 01 Jan 1970", SetCookie(r, AccessToken.Cookie));
    }

    [Fact]
    public async Task Logout_removes_both_cookies_also_when_the_session_already_ended()
    {
        // Not the fixture owner: a logout would end that session for every test.
        var client = await SignedInClient("leaving@example.com");
        var r = await client.PostAsync("/api/auth/logout", null);

        Assert.Equal(204, (int)r.StatusCode);
        Assert.Contains("expires=Thu, 01 Jan 1970", SetCookie(r, "session"));
        Assert.Contains("expires=Thu, 01 Jan 1970", SetCookie(r, AccessToken.Cookie));
        Assert.Equal(200, (int)(await client.GetAsync($"{Public}/forms")).StatusCode);

        var ended = await WithCookies("access=old").PostAsync("/api/auth/logout", null);
        Assert.Equal(204, (int)ended.StatusCode);
        Assert.Contains("expires=Thu, 01 Jan 1970", SetCookie(ended, AccessToken.Cookie));
    }

    [Fact]
    public async Task A_changed_password_ends_the_other_sessions_within_one_token_lifetime()
    {
        var time = new MovableTime(DateTimeOffset.UtcNow);
        await using var host = Fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(time)));
        var laptop = host.CreateClient();
        Assert.Equal(200, (int)(await Register(laptop, "pat@example.com")).StatusCode);
        Assert.Equal(200, (int)(await LogIn(laptop, "pat@example.com")).StatusCode);
        var issued = await laptop.PostAsync("/api/auth/token", null);
        await Fx.ProvisionAsync((Guid)(await Body(issued))["user"]!["tenantId"]!);
        // The laptop's last token, as a page that stopped renewing it holds it.
        var stale = WithCookies(SetCookie(issued, AccessToken.Cookie)!.Split(';')[0], host);
        var phone = host.CreateClient();
        Assert.Equal(200, (int)(await LogIn(phone, "pat@example.com")).StatusCode);

        var changed = await phone.PostAsJsonAsync("/api/auth/manage/info", new { oldPassword = Password, newPassword = "a new long passphrase" });

        Assert.Equal(200, (int)changed.StatusCode);
        // The phone changed it and stays signed in.
        Assert.Equal(200, (int)(await phone.PostAsync("/api/auth/token", null)).StatusCode);
        Assert.Equal(200, (int)(await phone.GetAsync("/api/form-types")).StatusCode);
        // The laptop cannot renew, and its token ends with its lifetime.
        Assert.Equal(401, (int)(await laptop.PostAsync("/api/auth/token", null)).StatusCode);
        time.Now += AccessToken.Lifetime - TimeSpan.FromSeconds(1);
        Assert.Equal(200, (int)(await stale.GetAsync("/api/form-types")).StatusCode);
        time.Now += TimeSpan.FromSeconds(1);
        await AssertExpired(await stale.GetAsync("/api/form-types"), "/api/form-types");
    }

    // The JwtBearer handler of a form API in another process finds the keys over HTTP.
    [Fact]
    public async Task The_published_documents_let_a_standard_validator_check_a_token()
    {
        var documents = new HttpDocumentRetriever(Fx.Factory.CreateClient()) { RequireHttps = false };
        var manager = new ConfigurationManager<OpenIdConnectConfiguration>(
            "http://localhost" + AccessToken.DiscoveryPath, new OpenIdConnectConfigurationRetriever(), documents);
        var config = await manager.GetConfigurationAsync(default);
        var token = SetCookie(await WithCookies(Fx.OwnerCookie).PostAsync("/api/auth/token", null), AccessToken.Cookie)!.Split(';')[0]["access=".Length..];

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = config.Issuer,
            ValidAudience = AccessToken.Audience,
            IssuerSigningKeys = config.SigningKeys,
        });

        Assert.True(result.IsValid, result.Exception?.Message);
        Assert.Equal("http://localhost" + AccessToken.KeysPath, config.JwksUri);
    }

    // A database of its own, because the other tests share the keys of the fixture.
    [Fact]
    public async Task A_new_key_is_published_before_it_signs_and_the_old_one_until_its_last_token_expired()
    {
        var start = DateTimeOffset.UtcNow;
        var time = new MovableTime(start);
        var auth = await Fx.CreateDatabaseAsync("auth_rotation");
        await using var host = Fx.Factory.WithWebHostBuilder(b => b
            .UseSetting("ConnectionStrings:Auth", auth)
            .ConfigureTestServices(s => s.AddSingleton<TimeProvider>(time)));
        await AuthSetup.MigrateAsync(host.Services, TextWriter.Null);
        var anonymous = host.CreateClient();
        async Task<SigningCredentials> SignerAt(DateTimeOffset at)
        {
            time.Now = at;
            await using var scope = host.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<SigningKeys>().SignerAsync();
        }
        async Task<string[]> Published(DateTimeOffset at)
        {
            time.Now = at;
            return [.. (await Body(await anonymous.GetAsync(AccessToken.KeysPath)))["keys"]!.AsArray().Select(k => (string)k!["kid"]!)];
        }

        var first = (await SignerAt(start)).Key.KeyId;
        Assert.Equal([first], await Published(start + SigningKeys.RotateAfter - TimeSpan.FromSeconds(1)));

        var rotation = start + SigningKeys.RotateAfter;
        var old = await SignerAt(rotation);
        var published = await Published(rotation);
        Assert.Equal(first, old.Key.KeyId);
        Assert.Equal(2, published.Length);
        var next = published[1];
        // The first request of this host loads both keys, before the new one signs.
        Assert.Equal(200, (int)(await WithCookies($"access={Token(old, rotation)}", host).GetAsync("/api/form-types")).StatusCode);

        var switched = rotation + SigningKeys.PublishLead;
        var signer = await SignerAt(switched);
        Assert.Equal(next, signer.Key.KeyId);
        Assert.Equal(200, (int)(await WithCookies($"access={Token(signer, switched)}", host).GetAsync("/api/form-types")).StatusCode);
        Assert.Equal([first, next], await Published(switched + AccessToken.Lifetime - TimeSpan.FromSeconds(1)));
        Assert.Equal([next], await Published(switched + AccessToken.Lifetime));

        // A day after it retired, the next rotation deletes it.
        await SignerAt(switched + SigningKeys.RotateAfter);
        await using var db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>().UseNpgsql(auth).Options);
        Assert.Equal(2, await db.SigningKeys.CountAsync());
        Assert.DoesNotContain(first, await db.SigningKeys.Select(k => k.Id).ToListAsync());
    }

    [Fact]
    public async Task The_private_key_is_stored_encrypted()
    {
        await Signer();
        await using var db = AuthDb();
        var key = await db.SigningKeys.FirstAsync();

        using var ecdsa = ECDsa.Create();
        Assert.ThrowsAny<CryptographicException>(() => ecdsa.ImportECPrivateKey(Convert.FromBase64String(key.PrivateKey), out _));
    }
}
