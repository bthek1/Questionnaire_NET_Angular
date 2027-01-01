using FormBuilder.Mobile.Core.Api.Auth;
using FormBuilder.Mobile.Core.Api.Form;
using FormBuilder.Mobile.Core.Offline;
using FormBuilder.Mobile.Core.Session;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Abstractions.Serialization;
using Microsoft.Kiota.Http.HttpClientLibrary;

namespace FormBuilder.Mobile.Core.Api;

// One HttpClient for both APIs, with the cookie jar, the way a browser on the proxy origin sends
// them: the session only to /api/auth, the access token to all of /api.
public sealed class ApiConnection
{
    internal static TimeSpan CallTimeout { get; set; } = TimeSpan.FromSeconds(30);

    private readonly HttpClientRequestAdapter _adapter;

    public ApiConnection(ServerAddress server, CookieJar jar, Func<System.Net.CookieContainer, HttpMessageHandler>? platformHandler = null, UserSession? session = null, ServerReach? reach = null)
    {
        Server = server;
        Session = session ?? new UserSession(jar);
        Reach = reach ?? new ServerReach();
        var inner = platformHandler?.Invoke(jar.Container)
            ?? new SocketsHttpHandler { CookieContainer = jar.Container, UseCookies = true };
        Http = new HttpClient(new SessionHandler(Session) { InnerHandler = new SaveCookiesHandler(jar) { InnerHandler = new ReachHandler(Reach, inner) } })
        {
            BaseAddress = server.Origin,
            // The live stream stays open; its reads are cancelled by the caller instead.
            Timeout = Timeout.InfiniteTimeSpan,
        };
        _adapter = new HttpClientRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: Http)
        {
            BaseUrl = server.ToString(),
        };
        Form = new FormApiClient(_adapter);
        Auth = new AuthApiClient(_adapter);
        Session.Use(this);
    }

    public ServerAddress Server { get; }
    public UserSession Session { get; }
    public ServerReach Reach { get; }
    public HttpClient Http { get; }
    public FormApiClient Form { get; }
    public AuthApiClient Auth { get; }

    // Sends a request of the generated clients, and throws an ApiError with the server's text.
    public async Task<T?> CallAsync<T>(RequestInformation call, ParsableFactory<T> read, CancellationToken cancel = default) where T : IParsable
    {
        using var response = await SendAsync(call, cancel).ConfigureAwait(false);
        await using var body = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        return await KiotaJsonSerializer.DeserializeAsync(body, read, cancel).ConfigureAwait(false);
    }

    public async Task CallAsync(RequestInformation call, CancellationToken cancel = default)
    {
        using var _ = await SendAsync(call, cancel).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAsync(RequestInformation call, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(CallTimeout);
        using var request = await _adapter.ConvertToNativeRequestAsync<HttpRequestMessage>(call, timeout.Token).ConfigureAwait(false)
            ?? throw new InvalidOperationException("No request");
        var response = await Http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        if (response.IsSuccessStatusCode) return response;
        using (response)
        {
            var problem = await Problem.ReadAsync(response, timeout.Token).ConfigureAwait(false);
            throw new ApiError(problem?.Message ?? $"The server answered {(int)response.StatusCode}.", (int)response.StatusCode);
        }
    }
}
