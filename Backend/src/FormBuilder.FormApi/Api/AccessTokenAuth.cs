using Microsoft.AspNetCore.Authorization;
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

    // The HttpClient that fetches the public keys from AuthApi. Tests give it an in-memory handler.
    public const string KeysClient = "auth-keys";

    // Validators reload the keys this often. The auth side publishes a new key for longer than this
    // before it signs with it (SigningKeys.PublishLead).
    public static readonly TimeSpan KeyRefresh = TimeSpan.FromMinutes(30);

    private const string KeysMissing = "access-token-keys-missing";

    // Settings (configuration keys):
    //   AUTH_URL   where FormApi reaches AuthApi for the public keys, without the proxy. Default
    //              http://localhost:8100. Plain http is allowed: it is a call inside the deployment.
    public static void AddAccessTokens(this IServiceCollection services, IConfiguration config)
    {
        // Secure by default: every endpoint needs a signed-in user unless it says
        // AllowAnonymous. A new endpoint cannot be public by accident.
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        services.AddHttpClient(KeysClient, http => http.Timeout = TimeSpan.FromSeconds(5));
        var authUrl = (config["AUTH_URL"] ?? "http://localhost:8100").TrimEnd('/');
        var auth = services.AddAuthentication(Scheme);
        auth.AddJwtBearer(Scheme);
        auth.Services.AddOptions<JwtBearerOptions>(Scheme).Configure<IServiceProvider, TimeProvider>((o, sp, time) =>
        {
            o.MapInboundClaims = false;
            var keys = new KeyDocuments(sp.GetRequiredService<IHttpClientFactory>().CreateClient(KeysClient));
            o.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                authUrl + AccessToken.DiscoveryPath, new OpenIdConnectConfigurationRetriever(), keys)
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
                // AuthApi has not answered since this process started, so no token can be checked.
                // Once the keys are loaded, they stay in use while AuthApi is down. The token handler
                // only reports "no keys" (IDX10500), so ask the retriever.
                OnAuthenticationFailed = ctx =>
                {
                    if (!keys.Loaded) ctx.HttpContext.Items[KeysMissing] = true;
                    return Task.CompletedTask;
                },
            };
        });
    }

    // A token that fails (expired, revoked key, forged) is a 401 on every form endpoint, public ones
    // included. Read as a visitor instead, an owner would get 404 for their own private forms and
    // could think they were lost. No cookie at all is a visitor.
    public static void UseAccessTokenCheck(this IApplicationBuilder app) => app.Use(async (http, next) =>
    {
        if (AccessToken.From(http.Request) is not null && http.User.IsVisitor())
        {
            await (http.Items.ContainsKey(KeysMissing) ? ApiResults.KeysMissing() : ApiResults.SessionExpired()).ExecuteAsync(http);
            return;
        }
        await next(http);
    });

    // The documents of /api/auth/.well-known from AuthApi, over plain HTTP inside the deployment.
    private sealed class KeyDocuments(HttpClient http) : IDocumentRetriever
    {
        private readonly HttpDocumentRetriever _http = new(http) { RequireHttps = false };

        // True once the public keys came, so a failed token is the token's fault.
        public bool Loaded { get; private set; }

        public async Task<string> GetDocumentAsync(string address, CancellationToken cancel)
        {
            var document = await _http.GetDocumentAsync(address, cancel);
            if (new Uri(address).AbsolutePath == AccessToken.KeysPath) Loaded = true;
            return document;
        }
    }
}
