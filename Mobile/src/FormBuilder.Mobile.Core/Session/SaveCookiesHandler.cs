namespace FormBuilder.Mobile.Core.Session;

// Loads the saved cookies before the first request, and saves the jar when a response sets a
// cookie. The platform handler below it reads and fills the jar.
public sealed class SaveCookiesHandler(CookieJar jar) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        await jar.LoadAsync();
        var response = await base.SendAsync(request, cancel);
        if (response.Headers.Contains("Set-Cookie")) await jar.SaveAsync();
        return response;
    }
}
