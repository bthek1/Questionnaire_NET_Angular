using System.Net;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Bridge;
using FormBuilder.Mobile.Core.Links;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Tests;

public class ShareLinkTextTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid Token = Guid.Parse("66666666-7777-8888-9999-000000000000");

    [Theory]
    [InlineData("https://forms.example.com/o/{t}/take/{k}")]
    [InlineData("  http://10.0.2.2:4200/o/{t}/take/{k}/?x=1#top \n")]
    [InlineData("formbuilder://o/{t}/take/{k}")]
    [InlineData("formbuilder:///o/{t}/take/{k}")]
    [InlineData("/o/{t}/take/{k}")]
    [InlineData("https://forms.example.com/o/{T}/take/{K}")]
    public void Reads_a_form_link(string text)
    {
        var parsed = ShareLinkText.Parse(Fill(text));

        Assert.Equal(new ParsedLink(LinkKind.Form, Tenant, Token), parsed);
        Assert.Equal(new ShareLink(Tenant, Token), parsed!.Link);
    }

    [Fact]
    public void Reads_a_battery_link() =>
        Assert.Equal(new ParsedLink(LinkKind.Battery, Tenant, Token), ShareLinkText.Parse(Fill("https://x/o/{t}/take-battery/{k}")));

    [Theory]
    [InlineData("https://x/take/{k}", LinkKind.Form)]
    [InlineData("formbuilder://take/{k}", LinkKind.Form)]
    [InlineData("/take-battery/{k}", LinkKind.Battery)]
    public void Reads_an_old_link_without_its_organisation(string text, LinkKind kind)
    {
        var parsed = ShareLinkText.Parse(Fill(text));

        Assert.Equal(new ParsedLink(kind, null, Token), parsed);
        Assert.Null(parsed!.Link);
    }

    [Theory]
    [InlineData("https://x/o/{t}", LinkKind.FormList)]
    [InlineData("https://x/o/{t}/forms?search=a", LinkKind.FormList)]
    [InlineData("formbuilder://o/{t}/batteries", LinkKind.BatteryList)]
    public void Reads_the_public_page_of_an_organisation(string text, LinkKind kind)
    {
        var parsed = ShareLinkText.Parse(Fill(text));

        Assert.Equal(new ParsedLink(kind, Tenant, Guid.Empty), parsed);
        Assert.Null(parsed!.Link);
    }

    [Theory]
    [InlineData("https://x/o/not-a-guid")]
    [InlineData("https://x/o/{t}/forms/new")]
    [InlineData("https://x/forms")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("{k}")]
    [InlineData("https://x/o/{t}/results/{k}")]
    [InlineData("https://x/forms/{k}/results")]
    [InlineData("https://x/o/not-a-guid/take/{k}")]
    [InlineData("https://x/o/{t}/take/{k}/more")]
    [InlineData("ftp://x/o/{t}/take/{k}")]
    [InlineData("javascript:alert(1)")]
    public void Refuses_anything_else(string? text) => Assert.Null(ShareLinkText.Parse(text is null ? null : Fill(text)));

    private static string Fill(string text) => text
        .Replace("{t}", Tenant.ToString()).Replace("{k}", Token.ToString())
        .Replace("{T}", Tenant.ToString().ToUpperInvariant()).Replace("{K}", Token.ToString().ToUpperInvariant());
}

public class OpenLinkViewModelTests
{
    private static readonly BuildInfo Build = new("http://10.0.2.2:4200", AllowPlainHttp: true);
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Token = Guid.NewGuid();

    private static (OpenLinkViewModel, FakeHandler, FakeNavigator) Model(Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var handler = new FakeHandler(answer);
        var navigator = new FakeNavigator();
        return (new OpenLinkViewModel(new Connections(new CookieJar(new MemoryStore()), _ => handler), new MemorySettings(), Build, navigator), handler, navigator);
    }

    private static HttpResponseMessage Problem(HttpStatusCode status) =>
        FakeHandler.Json("""{"title":"Not found","status":404,"detail":"Share link not found."}""", status);

    [Fact]
    public async Task Opens_a_form_link_without_asking_the_server()
    {
        var (vm, handler, navigator) = Model(_ => throw new InvalidOperationException("no request expected"));
        vm.Text = $"https://x/o/{Tenant}/take/{Token}";

        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Equal(new ShareLink(Tenant, Token), navigator.Opened.Single().Link);
        Assert.Empty(handler.Paths);
        Assert.False(vm.HasError || vm.IsBusy);
    }

    [Fact]
    public async Task Finds_the_organisation_of_an_old_link()
    {
        var (vm, handler, navigator) = Model(_ => FakeHandler.Json($$"""{"tenantId":"{{Tenant}}"}"""));
        vm.Text = $"https://x/take/{Token}";

        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Equal($"/api/share-links/{Token}", handler.Paths.Single());
        Assert.Equal(new ShareLink(Tenant, Token), navigator.Opened.Single().Link);
    }

    [Fact]
    public async Task An_old_link_that_leads_nowhere_says_what_the_web_says()
    {
        var (vm, _, navigator) = Model(_ => Problem(HttpStatusCode.NotFound));
        vm.Text = $"/take/{Token}";

        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Empty(navigator.Opened);
        Assert.Equal("Form not found.", vm.Error);
        Assert.Equal("The link may be invalid, or the form has been removed or is private.", vm.Hint);
    }

    [Fact]
    public async Task Says_when_the_server_cannot_be_reached()
    {
        var (vm, _, navigator) = Model(_ => throw new HttpRequestException("down"));
        vm.Text = $"/take/{Token}";

        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Empty(navigator.Opened);
        Assert.Equal(OpenLinkViewModel.Unreachable, vm.Error);
        Assert.Null(vm.Hint);
    }

    [Fact]
    public async Task A_server_error_is_not_a_missing_form()
    {
        var (vm, _, _) = Model(_ => Problem(HttpStatusCode.InternalServerError));
        vm.Text = $"/take/{Token}";

        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Equal(OpenLinkViewModel.Unreachable, vm.Error);
    }

    [Theory]
    [InlineData("/o/{t}/take-battery/{k}", 0)]
    [InlineData("/take-battery/{k}", 1)]
    public async Task Opens_a_battery_link_also_an_old_one(string text, int requests)
    {
        var (vm, handler, navigator) = Model(_ => FakeHandler.Json($$"""{"tenantId":"{{Tenant}}"}"""));
        vm.Text = text.Replace("{t}", Tenant.ToString()).Replace("{k}", Token.ToString());

        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Equal(new ShareLink(Tenant, Token), Assert.Single(navigator.Batteries));
        Assert.Empty(navigator.Opened);
        Assert.Equal(requests, handler.Paths.Count);
    }

    [Theory]
    [InlineData("forms")]
    [InlineData("batteries")]
    public async Task Opens_the_public_list_of_an_organisation(string kind)
    {
        var (vm, handler, navigator) = Model(_ => throw new InvalidOperationException("no request expected"));
        vm.Text = $"https://x/o/{Tenant}/{kind}";

        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Equal((kind, Tenant), Assert.Single(navigator.Lists));
        Assert.Empty(handler.Paths);
        Assert.False(vm.HasError || vm.IsBusy);
    }

    [Fact]
    public async Task An_old_battery_link_that_leads_nowhere_names_the_battery()
    {
        var (vm, _, navigator) = Model(_ => Problem(HttpStatusCode.NotFound));
        vm.Text = $"/take-battery/{Token}";

        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Empty(navigator.Batteries);
        Assert.Equal("Battery not found.", vm.Error);
        Assert.Equal("The link may be invalid, or the battery has been removed or is private.", vm.Hint);
    }

    [Fact]
    public async Task Refuses_text_that_is_not_a_link()
    {
        var (vm, handler, navigator) = Model(_ => throw new InvalidOperationException("no request expected"));
        vm.Text = "not a link";

        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Equal("This is not a share link.", vm.Error);
        Assert.Empty(navigator.Opened);
        Assert.Empty(handler.Paths);
    }

    [Fact]
    public async Task A_new_try_clears_the_last_message()
    {
        var (vm, _, navigator) = Model(_ => Problem(HttpStatusCode.NotFound));
        vm.Text = $"/take/{Token}";
        await vm.OpenCommand.ExecuteAsync(null);

        vm.Text = $"/o/{Tenant}/take/{Token}";
        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Null(vm.Error);
        Assert.Null(vm.Hint);
        Assert.Single(navigator.Opened);
    }
}

public class LinkInboxTests
{
    [Fact]
    public async Task Keeps_the_newest_link_until_the_app_is_ready()
    {
        List<string> opened = [];
        var inbox = new LinkInbox(link => { opened.Add(link); return Task.CompletedTask; });

        await inbox.ReceiveAsync("formbuilder://a");
        await inbox.ReceiveAsync("formbuilder://b");
        Assert.Empty(opened);

        await inbox.ReadyAsync();
        await inbox.ReadyAsync();
        await inbox.ReceiveAsync("formbuilder://c");

        Assert.Equal(["formbuilder://b", "formbuilder://c"], opened);
    }

    [Fact]
    public async Task Ignores_an_empty_link()
    {
        List<string> opened = [];
        var inbox = new LinkInbox(link => { opened.Add(link); return Task.CompletedTask; });

        await inbox.ReceiveAsync(null);
        await inbox.ReadyAsync();
        await inbox.ReceiveAsync(" ");

        Assert.Empty(opened);
    }
}
