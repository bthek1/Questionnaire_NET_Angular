namespace FormBuilder.Mobile.Core.Session;

// Saves the jar when a response sets a cookie. The platform handler below it fills the jar.
public sealed class SaveCookiesHandler(CookieJar jar) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var response = await base.SendAsync(request, cancel);
        if (response.Headers.Contains("Set-Cookie")) await jar.SaveAsync();
        return response;
    }
}
