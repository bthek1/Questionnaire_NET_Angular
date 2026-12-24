using System.Net;
using System.Text.Json;

namespace FormBuilder.Mobile.Core.Session;

// The cookies of the APIs, as a browser keeps them: `session` (path /api/auth), `access` (path
// /api) and `visitor`. They are saved after every response that sets one, so the app is still
// signed in, and is still the same visitor, after a restart. The cookies never reach the web view.
public sealed class CookieJar(ISecretStore store)
{
    private const string Key = "cookies";

    // One container for the life of the app: the platform handler keeps the one it was given.
    public CookieContainer Container { get; } = new();

    private Task? _loading;

    // Once per app run; every request waits for it (SaveCookiesHandler), so nothing blocks the
    // main thread at start and no request goes out before the saved cookies are in.
    public Task LoadAsync() => _loading ??= LoadSavedAsync();

    private async Task LoadSavedAsync()
    {
        if (await store.GetAsync(Key) is not { } json) return;
        try
        {
            foreach (var c in JsonSerializer.Deserialize<List<Saved>>(json) ?? [])
                Container.Add(new Cookie(c.Name, c.Value, c.Path, c.Domain)
                {
                    Expires = c.Expires ?? DateTime.MinValue,
                    Secure = c.Secure,
                    HttpOnly = c.HttpOnly,
                });
        }
        catch (Exception e) when (e is JsonException or CookieException)
        {
            // A broken entry signs the user out instead of stopping the app.
            store.Remove(Key);
        }
    }

    // Whether the auth side would get a session cookie; the session behind it may have ended.
    public bool HasSession(Uri origin) =>
        Container.GetCookies(new Uri(origin, "/api/auth/token")).Any(c => c.Name == "session");

    public Task SaveAsync()
    {
        var cookies = Container.GetAllCookies()
            .Where(c => !c.Expired)
            .Select(c => new Saved(c.Name, c.Value, c.Path, c.Domain, c.Expires == DateTime.MinValue ? null : c.Expires.ToUniversalTime(), c.Secure, c.HttpOnly))
            .ToList();
        return store.SetAsync(Key, JsonSerializer.Serialize(cookies));
    }

    public void Clear()
    {
        foreach (Cookie c in Container.GetAllCookies()) c.Expired = true;
        store.Remove(Key);
    }

    private sealed record Saved(string Name, string Value, string Path, string Domain, DateTime? Expires, bool Secure, bool HttpOnly);
}
