using System.Net;
using System.Text.RegularExpressions;
using FormBuilder.Mobile.Core.Api;

namespace FormBuilder.Mobile.Core.Session;

// apiInterceptor of the web app, for every request: the lists, the survey bridge and the stream.
// - An expired access token is renewed once, shared by all requests that failed at the same time,
//   and the request is sent again. When the session has ended it is sent as a visitor's.
// - When the auth side does not answer, the session stays and the caller gets the 401.
// - Any other 401 while signed in means that the session ended.
// - While a new organisation is set up the API refuses a request before it does anything, so any
//   method is safe to send again.
public sealed partial class SessionHandler(UserSession session) : DelegatingHandler
{
    private const int SetupRetries = 30;
    private static readonly TimeSpan SetupRetry = TimeSpan.FromSeconds(1);

    // UserSession handles a 401 of these itself.
    [GeneratedRegex("/auth/(login|logout|me|token)$")]
    private static partial Regex SessionCall { get; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        // Read now: a body from a stream can be read only once.
        var body = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false);
        var response = await SendWhenReadyAsync(request, body, cancel).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.Unauthorized || SessionCall.IsMatch(request.RequestUri!.AbsolutePath)) return response;

        if ((await Problem.ReadAsync(response, cancel).ConfigureAwait(false))?.Type == Problem.SessionExpired)
        {
            try
            {
                await session.RenewAsync().WaitAsync(cancel).ConfigureAwait(false);
            }
            catch (Exception e) when (ApiError.IsExpected(e) && !cancel.IsCancellationRequested)
            {
                return response;
            }
            response.Dispose();
            response = await SendWhenReadyAsync(request, body, cancel).ConfigureAwait(false);
        }
        if (response.StatusCode == HttpStatusCode.Unauthorized) session.Expire();
        return response;
    }

    private async Task<HttpResponseMessage> SendWhenReadyAsync(HttpRequestMessage request, byte[]? body, CancellationToken cancel)
    {
        var waiting = false;
        try
        {
            for (var retry = 0; ; retry++)
            {
                var response = await base.SendAsync(Copy(request, body), cancel).ConfigureAwait(false);
                if (response.StatusCode != HttpStatusCode.ServiceUnavailable || retry == SetupRetries
                    || (await Problem.ReadAsync(response, cancel).ConfigureAwait(false))?.Type != Problem.SettingUp) return response;
                response.Dispose();
                if (!waiting) session.SettingUp(1);
                waiting = true;
                await Task.Delay(SetupRetry, session.Time, cancel).ConfigureAwait(false);
            }
        }
        finally
        {
            if (waiting) session.SettingUp(-1);
        }
    }

    // A platform handler may change or dispose the request it sends.
    private static HttpRequestMessage Copy(HttpRequestMessage request, byte[]? body)
    {
        var copy = new HttpRequestMessage(request.Method, request.RequestUri) { Version = request.Version, VersionPolicy = request.VersionPolicy };
        foreach (var (name, values) in request.Headers) copy.Headers.TryAddWithoutValidation(name, values);
        foreach (var (name, value) in request.Options) copy.Options.TryAdd(name, value);
        if (body is null) return copy;
        copy.Content = new ByteArrayContent(body);
        foreach (var (name, values) in request.Content!.Headers) copy.Content.Headers.TryAddWithoutValidation(name, values);
        return copy;
    }
}
