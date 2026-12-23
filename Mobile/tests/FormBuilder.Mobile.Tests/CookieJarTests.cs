using System.Net;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Tests;

public class CookieJarTests
{
    private static readonly Uri Origin = new("https://forms.example.com");

    [Fact]
    public async Task A_new_jar_gets_the_saved_cookies_with_their_paths()
    {
        var store = new MemoryStore();
        var jar = new CookieJar(store);
        jar.Container.Add(new Cookie("session", "s", "/api/auth", Origin.Host) { Secure = true, HttpOnly = true, Expires = DateTime.UtcNow.AddDays(14) });
        jar.Container.Add(new Cookie("access", "a", "/api", Origin.Host) { Secure = true, HttpOnly = true, Expires = DateTime.UtcNow.AddDays(14) });
        await jar.SaveAsync();

        var restarted = new CookieJar(store);
        await restarted.LoadAsync();

        Assert.Equal("session=s; access=a", restarted.Container.GetCookieHeader(new Uri(Origin, "/api/auth/token")));
        Assert.Equal("access=a", restarted.Container.GetCookieHeader(new Uri(Origin, "/api/forms")));
        Assert.Equal("", restarted.Container.GetCookieHeader(new Uri("http://forms.example.com/api/forms")));
    }

    [Fact]
    public async Task Expired_cookies_are_not_saved()
    {
        var store = new MemoryStore();
        var jar = new CookieJar(store);
        jar.Container.Add(new Cookie("old", "x", "/", Origin.Host) { Expires = DateTime.UtcNow.AddMinutes(-1) });
        await jar.SaveAsync();
        Assert.Equal("[]", store.Values["cookies"]);
    }

    [Fact]
    public async Task Clear_signs_out_on_the_same_container()
    {
        var store = new MemoryStore();
        var jar = new CookieJar(store);
        var container = jar.Container;
        jar.Container.Add(new Cookie("session", "s", "/api/auth", Origin.Host));
        await jar.SaveAsync();

        jar.Clear();

        Assert.Same(container, jar.Container);
        Assert.Equal("", jar.Container.GetCookieHeader(new Uri(Origin, "/api/auth/token")));
        Assert.False(store.Values.ContainsKey("cookies"));
    }

    [Fact]
    public async Task A_broken_saved_value_is_dropped()
    {
        var store = new MemoryStore();
        store.Values["cookies"] = "{not json";
        var jar = new CookieJar(store);
        await jar.LoadAsync();
        Assert.Empty(jar.Container.GetAllCookies());
        Assert.False(store.Values.ContainsKey("cookies"));
    }

    [Fact]
    public async Task The_handler_saves_only_when_a_response_sets_a_cookie()
    {
        var store = new MemoryStore();
        var jar = new CookieJar(store);
        var inner = new FakeHandler(r =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            if (r.RequestUri!.AbsolutePath == "/sets") response.Headers.Add("Set-Cookie", "visitor=v; path=/");
            return response;
        });
        using var http = new HttpClient(new SaveCookiesHandler(jar) { InnerHandler = inner }) { BaseAddress = Origin };

        await http.GetAsync("/plain");
        Assert.Equal(0, store.Writes);
        await http.GetAsync("/sets");
        Assert.Equal(1, store.Writes);
    }
}
