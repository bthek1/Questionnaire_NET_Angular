using System.Security.Cryptography;

namespace FormBuilder.Api.Data;

// The anonymous signature on every form event: a random id in a cookie, so events from one
// browser can be told from another's. It identifies a browser, not a person, and grants no
// access. The raw id never leaves the server except in that browser's own cookie.
public class VisitorIdentity(IHttpContextAccessor http, IHostEnvironment env)
{
    public const string CookieName = "visitor";
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(180);

    private Guid? _id;

    // Call this only when writing an event: the first call in a new browser sets the cookie.
    // Null outside a web request (the command line).
    public Guid? GetOrCreate()
    {
        if (_id is not null || http.HttpContext is not { } ctx) return _id;
        if (Guid.TryParseExact(ctx.Request.Cookies[CookieName], "D", out var sent) && sent != Guid.Empty)
            return _id = sent;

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

    // What an owner sees instead of the id. Hashed with the owner, so one owner recognises a
    // returning visitor but two owners cannot match their codes. The id is random, so the hash
    // needs no secret.
    public static string? Code(Guid ownerId, Guid? visitorId) => visitorId is { } id
        ? Convert.ToHexStringLower(SHA256.HashData([.. ownerId.ToByteArray(), .. id.ToByteArray()]))[..8]
        : null;
}
