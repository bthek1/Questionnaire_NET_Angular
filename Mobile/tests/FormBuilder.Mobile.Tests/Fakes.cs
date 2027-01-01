using System.Net;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Tests;

public sealed class MemoryStore : ISecretStore
{
    public Dictionary<string, string> Values { get; } = [];
    public int Writes { get; private set; }

    public Task<string?> GetAsync(string key) => Task.FromResult(Values.GetValueOrDefault(key));

    public Task SetAsync(string key, string value)
    {
        Writes++;
        Values[key] = value;
        return Task.CompletedTask;
    }

    public void Remove(string key) => Values.Remove(key);
}

// Answers each request from a function of its path, and records the paths.
public sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    public List<string> Paths { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        Paths.Add(request.RequestUri!.PathAndQuery);
        return Task.FromResult(answer(request));
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
}

public sealed class MemorySettings : ISettings
{
    public Dictionary<string, string> Values { get; } = [];
    public string? Get(string key) => Values.GetValueOrDefault(key);
    public void Set(string key, string value) => Values[key] = value;
}

public sealed class FakeNavigator : INavigator
{
    public List<(FormBuilder.Mobile.Core.Bridge.ShareLink Link, string Title)> Opened { get; } = [];

    public Task OpenFormAsync(FormBuilder.Mobile.Core.Bridge.ShareLink link, string title)
    {
        Opened.Add((link, title));
        return Task.CompletedTask;
    }

    public List<FormBuilder.Mobile.Core.Offline.UnsentRow> Kept { get; } = [];

    public Task OpenKeptAnswersAsync(FormBuilder.Mobile.Core.Offline.UnsentRow row)
    {
        Kept.Add(row);
        return Task.CompletedTask;
    }

    public List<FormBuilder.Mobile.Core.Bridge.ShareLink> Batteries { get; } = [];

    public Task OpenBatteryAsync(FormBuilder.Mobile.Core.Bridge.ShareLink link)
    {
        Batteries.Add(link);
        return Task.CompletedTask;
    }

    // The lists opened, as "forms" or "batteries" and the organisation.
    public List<(string Kind, Guid Tenant)> Lists { get; } = [];

    public Task OpenFormListAsync(Guid tenant)
    {
        Lists.Add(("forms", tenant));
        return Task.CompletedTask;
    }

    public Task OpenBatteryListAsync(Guid tenant)
    {
        Lists.Add(("batteries", tenant));
        return Task.CompletedTask;
    }

    // The sign-in screens opened, and the email given to the last one.
    public List<SignInScreen> SignIn { get; } = [];
    public string? SignInEmail { get; private set; }
    public int Closed { get; private set; }

    public Task OpenSignInAsync(SignInScreen screen, string email = "")
    {
        SignIn.Add(screen);
        SignInEmail = email;
        return Task.CompletedTask;
    }

    public Task CloseSignInAsync()
    {
        Closed++;
        return Task.CompletedTask;
    }

    public Action? FormsClosed { get; set; }

    public Task CloseFormsAsync()
    {
        FormsClosed?.Invoke();
        return Task.CompletedTask;
    }
}
