namespace FormBuilder.Common;

// The short-lived token that the auth side signs and the form side checks (issue #23). It travels
// in the HttpOnly cookie `access`, so JavaScript never sees it. The session itself is the cookie
// `session`, which only reaches /api/auth.
public static class AccessToken
{
    public const string AuthPrefix = "/api/auth";

    public const string Cookie = "access";
    public const string CookiePath = "/api";

    // The cookie outlives its token on purpose. An expired token then still arrives and gets a 401,
    // so an owner is never silently read as a visitor (who would get 404 for their private forms).
    public static readonly TimeSpan CookieLifetime = TimeSpan.FromDays(14);

    // Also the longest that a changed password or a logout leaves an old token working.
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    public const string Issuer = "form-builder-auth";
    public const string Audience = "form-builder-forms";
    public const string Algorithm = "ES256";
    public const string UserId = "sub";

    public const string DiscoveryPath = AuthPrefix + "/.well-known/openid-configuration";
    public const string KeysPath = AuthPrefix + "/.well-known/jwks";

    // The app renews the token on this type and sends the request again (api/http.ts).
    public const string ExpiredType = "/problems/session-expired";

    public static string? From(HttpRequest request) =>
        request.Cookies[Cookie] is { Length: > 0 } token ? token : null;

    public static bool IsAuthPath(PathString path) => path.StartsWithSegments(AuthPrefix);
}
