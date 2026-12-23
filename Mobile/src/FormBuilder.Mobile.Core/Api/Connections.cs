using System.Net;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Core.Api;

// The connection to the server the user chose. Changing the server keeps the cookie jar, whose
// cookies belong to their own host anyway.
public sealed class Connections(CookieJar jar, Func<CookieContainer, HttpMessageHandler>? platformHandler = null)
{
    public ApiConnection? Current { get; private set; }

    // The current connection, or one to the saved server (else the build's default) at app start.
    public ApiConnection Saved(ISettings settings, BuildInfo build) =>
        Current ?? Use(ServerAddress.Parse(settings.Get(ServerKey) ?? build.DefaultServer, build.AllowPlainHttp));

    public const string ServerKey = "server";

    public ApiConnection Use(ServerAddress server)
    {
        if (Current?.Server != server) Current = new ApiConnection(server, jar, platformHandler);
        return Current;
    }
}
