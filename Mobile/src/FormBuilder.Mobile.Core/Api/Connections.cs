using System.Net;
using FormBuilder.Mobile.Core.Offline;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Core.Api;

// The connection to the server the user chose. Changing the server keeps the cookie jar, whose
// cookies belong to their own host anyway; the session starts again as the one of that host.
public sealed class Connections(CookieJar jar, Func<CookieContainer, HttpMessageHandler>? platformHandler = null, TimeProvider? time = null)
{
    public ApiConnection? Current { get; private set; }
    public event Action? ServerChanged;

    // These two are one object each for the life of the app, so pages can bind to them.
    public ServerReach Reach { get; } = new();
    public UserSession Session { get; } = new(jar, time);

    // The current connection, or one to the saved server (else the build's default) at app start.
    public ApiConnection Saved(ISettings settings, BuildInfo build) =>
        Current ?? Use(ServerAddress.Parse(settings.Get(ServerKey) ?? build.DefaultServer, build.AllowPlainHttp));

    public const string ServerKey = "server";

    public ApiConnection Use(ServerAddress server)
    {
        if (Current is { } current && current.Server == server) return current;
        var isOther = Current is not null;
        Current = new ApiConnection(server, jar, platformHandler, Session, Reach);
        if (isOther) ServerChanged?.Invoke();
        return Current;
    }
}
