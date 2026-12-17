using System.Security.Cryptography;

namespace FormBuilder.FormApi.Data;

// The anonymous signature on every form event: a random id in a cookie, so events from one
// browser can be told from another's. It identifies a browser, not a person, and grants no
// access. The raw id never leaves the server except in that browser's own cookie.
public class VisitorIdentity(IHttpContextAccessor http, IHostEnvironment env)
{
    public const string CookieName = "visitor";
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(180);

    private Guid? _id;

    // The id this browser already has, for a read: it never sets the cookie.
    public Guid? Current =>
        _id ?? (Guid.TryParseExact(http.HttpContext?.Request.Cookies[CookieName], "D", out var sent) && sent != Guid.Empty
            ? sent
            : null);

    // Call this only when writing an event: the first call in a new browser sets the cookie.
    // Null outside a web request (the command line).
    public Guid? GetOrCreate()
    {
        if (_id is not null || http.HttpContext is not { } ctx) return _id;
        if (Current is { } sent) return _id = sent;

        // Version 4, not 7: a version 7 id would reveal when the visitor first came.
        var id = Guid.NewGuid();
        ctx.Response.Cookies.Append(CookieName, id.ToString("D"), new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            // The same rule as the sign-in cookie in AuthSetup.
            Secure = !env.IsDevelopment() || ctx.Request.IsHttps,
            MaxAge = Lifetime,
        });
        return _id = id;
    }

    // What the API shows instead of the id. Hashed with a scope: the tenant's id for an owner, who
    // then recognises a returning visitor on all their forms, and the form's id for a respondent.
    // Codes from two scopes cannot be matched. The id is random, so the hash needs no secret.
    public static string? Code(Guid scope, Guid? visitorId) => visitorId is { } id
        ? Convert.ToHexStringLower(SHA256.HashData([.. scope.ToByteArray(), .. id.ToByteArray()]))[..8]
        : null;
}
