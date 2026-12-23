using FormBuilder.Mobile.Core.Api.Auth;
using FormBuilder.Mobile.Core.Api.Form;
using FormBuilder.Mobile.Core.Session;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;

namespace FormBuilder.Mobile.Core.Api;

// One HttpClient for both APIs, with the cookie jar, the way a browser on the proxy origin sends
// them: the session only to /api/auth, the access token to all of /api.
public sealed class ApiConnection
{
    public ApiConnection(ServerAddress server, CookieJar jar, Func<System.Net.CookieContainer, HttpMessageHandler>? platformHandler = null)
    {
        Server = server;
        var inner = platformHandler?.Invoke(jar.Container)
            ?? new SocketsHttpHandler { CookieContainer = jar.Container, UseCookies = true };
        Http = new HttpClient(new SaveCookiesHandler(jar) { InnerHandler = inner })
        {
            BaseAddress = server.Origin,
            // The live stream stays open; its reads are cancelled by the caller instead.
            Timeout = Timeout.InfiniteTimeSpan,
        };
        var adapter = new HttpClientRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: Http)
        {
            BaseUrl = server.ToString(),
        };
        Form = new FormApiClient(adapter);
        Auth = new AuthApiClient(adapter);
    }

    public ServerAddress Server { get; }
    public HttpClient Http { get; }
    public FormApiClient Form { get; }
    public AuthApiClient Auth { get; }
}
