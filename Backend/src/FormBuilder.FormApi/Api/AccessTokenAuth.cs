using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace FormBuilder.FormApi.Api;

// How the form side knows who is signed in: the access token in the `access` cookie, checked with
// the public keys of the auth side. The form side never reads the session cookie.
public static class AccessTokenAuth
{
    public const string Scheme = "AccessToken";

    // Validators reload the keys this often. The auth side publishes a new key for longer than this
    // before it signs with it (SigningKeys.PublishLead).
    public static readonly TimeSpan KeyRefresh = TimeSpan.FromMinutes(30);

    // `documents` fetches the discovery document and the keys. While both sides run in one process
    // it reads them without HTTP; a separate form API passes an HttpDocumentRetriever.
    public static AuthenticationBuilder AddAccessTokens(this AuthenticationBuilder auth, Func<IServiceProvider, IDocumentRetriever> documents)
    {
        auth.AddJwtBearer(Scheme);
        auth.Services.AddOptions<JwtBearerOptions>(Scheme).Configure<IServiceProvider, TimeProvider>((o, sp, time) =>
        {
            o.MapInboundClaims = false;
            o.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                "http://auth" + AccessToken.DiscoveryPath, new OpenIdConnectConfigurationRetriever(), documents(sp))
            {
                AutomaticRefreshInterval = KeyRefresh,
                RefreshInterval = TimeSpan.FromMinutes(1),
            };
            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = AccessToken.Issuer,
                ValidAudience = AccessToken.Audience,
                ValidAlgorithms = [AccessToken.Algorithm],
                NameClaimType = AccessToken.UserId,
                RequireSignedTokens = true,
                RequireExpirationTime = true,
                // No grace period: the lifetime is the promise of how long a revoked session lasts.
                ClockSkew = TimeSpan.Zero,
                LifetimeValidator = (notBefore, expires, _, _) =>
                {
                    var now = time.GetUtcNow().UtcDateTime;
                    return expires > now && (notBefore is null || notBefore <= now);
                },
            };
            o.Events = new JwtBearerEvents
            {
                // Only the cookie. JavaScript never holds a token, so none may come in a header.
                OnMessageReceived = ctx =>
                {
                    if (AccessToken.From(ctx.Request) is { } token) ctx.Token = token;
                    else ctx.NoResult();
                    return Task.CompletedTask;
                },
            };
        });
        return auth;
    }

    // A token that fails (expired, revoked key, forged) is a 401 on every form endpoint, public ones
    // included. Read as a visitor instead, an owner would get 404 for their own private forms and
    // could think they were lost. No cookie at all is a visitor.
    public static void UseAccessTokenCheck(this IApplicationBuilder app) => app.Use(async (http, next) =>
    {
        if (!AccessToken.IsAuthPath(http.Request.Path) && AccessToken.From(http.Request) is not null && http.User.IsVisitor())
        {
            await ApiResults.SessionExpired().ExecuteAsync(http);
            return;
        }
        await next(http);
    });
}
