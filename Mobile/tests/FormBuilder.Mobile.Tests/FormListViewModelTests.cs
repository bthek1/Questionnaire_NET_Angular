using System.Net;
using System.Web;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Lists;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Tests;

public class FormListViewModelTests
{
    static FormListViewModelTests() => FormListViewModel.SearchDelay = TimeSpan.Zero;

    private static readonly BuildInfo Build = new("http://10.0.2.2:4200", AllowPlainHttp: true);
    private static readonly Guid Tenant = Guid.NewGuid();

    private static string Form(string name, string? startedAt = null, string? submittedAt = null, Guid? token = null) =>
        $$"""
        {"id":"{{Guid.NewGuid()}}","name":"{{name}}","formType":{"title":"Intake"},"tenantId":"{{Tenant}}",
         "shareToken":"{{(submittedAt is null ? token ?? Guid.NewGuid() : Guid.Empty)}}",
         "startedAt":{{(startedAt is null ? "null" : $"\"{startedAt}\"")}},"submittedAt":{{(submittedAt is null ? "null" : $"\"{submittedAt}\"")}}}
        """;

    private static string Page(int total, params string[] items) =>
        $$"""{"items":[{{string.Join(",", items)}}],"total":{{total}},"page":1,"pageSize":25}""";

    private static (FormListViewModel, FakeHandler) Model(Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var handler = new FakeHandler(answer);
        return (new FormListViewModel(new Connections(new CookieJar(new MemoryStore()), _ => handler), new MemorySettings(), Build, new FakeNavigator()), handler);
    }

    private static string Query(string path, string key) => HttpUtility.ParseQueryString(new Uri("http://x" + path).Query)[key] ?? "";

    [Fact]
    public async Task Shows_rows_with_their_status_and_opens_only_unsubmitted_ones()
    {
        var (vm, handler) = Model(_ => FakeHandler.Json(Page(3,
            Form("New"), Form("Started", startedAt: "2026-12-01T00:00:00Z"), Form("Done", "2026-12-01T00:00:00Z", "2026-12-02T00:00:00Z"))));

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(["Pending", "In progress", "Submitted"], vm.Items.Select(r => r.StatusLabel));
        Assert.Equal([true, true, false], vm.Items.Select(r => r.CanOpen));
        Assert.Equal("Intake", vm.Items[0].TypeTitle);
        Assert.Equal("/api/public/forms?page=1&pageSize=25", handler.Paths.Single());
        Assert.False(vm.IsLoading || vm.IsEmpty || vm.HasNoMatches || vm.HasError);
    }

    [Fact]
    public async Task Uses_the_saved_server()
    {
        var handler = new FakeHandler(_ => FakeHandler.Json(Page(0)));
        var settings = new MemorySettings();
        settings.Values[Connections.ServerKey] = "http://192.0.2.7:4200";
        var connections = new Connections(new CookieJar(new MemoryStore()), _ => handler);
        await new FormListViewModel(connections, settings, Build, new FakeNavigator()).LoadCommand.ExecuteAsync(null);
        Assert.Equal("http://192.0.2.7:4200", connections.Current!.Server.ToString());
    }

    [Fact]
    public async Task Loads_the_next_page_until_every_row_is_there()
    {
        var (vm, handler) = Model(r => FakeHandler.Json(Query(r.RequestUri!.PathAndQuery, "page") == "1"
            ? Page(27, Enumerable.Range(0, 25).Select(i => Form($"F{i}")).ToArray())
            : Page(27, Form("F25"), Form("F26"))));
        var firstPages = 0;
        vm.FirstPageLoaded += () => firstPages++;

        await vm.LoadCommand.ExecuteAsync(null);
        await vm.LoadMoreCommand.ExecuteAsync(null);
        await vm.LoadMoreCommand.ExecuteAsync(null);

        Assert.Equal(27, vm.Items.Count);
        Assert.Equal(1, firstPages);
        Assert.Equal(["1", "2"], handler.Paths.Select(p => Query(p, "page")));
    }

    [Fact]
    public async Task Search_status_and_order_reload_from_the_first_page()
    {
        var (vm, handler) = Model(_ => FakeHandler.Json(Page(1, Form("Match"))));
        await vm.LoadCommand.ExecuteAsync(null);

        vm.Search = "  intake  ";
        await WaitFor(() => handler.Paths.Count == 2);
        vm.Status = FormListViewModel.Statuses.Single(s => s.Label == "In progress");
        vm.Sort = FormListViewModel.Sorts.Single(s => s.Label == "Name, A to Z");
        await WaitFor(() => handler.Paths.Count == 4 && !vm.IsLoading);

        var last = handler.Paths[^1];
        Assert.Equal(("intake", "in_progress", "name", "1"), (Query(last, "search"), Query(last, "status"), Query(last, "sort"), Query(last, "page")));
        Assert.Single(vm.Items);
    }

    [Fact]
    public async Task Typing_sends_one_search()
    {
        FormListViewModel.SearchDelay = TimeSpan.FromMilliseconds(50);
        try
        {
            var (vm, handler) = Model(_ => FakeHandler.Json(Page(0)));
            foreach (var text in new[] { "i", "in", "int" }) vm.Search = text;
            await WaitFor(() => handler.Paths.Count == 1 && !vm.IsLoading);
            await Task.Delay(100);
            Assert.Equal("int", Query(Assert.Single(handler.Paths), "search"));
        }
        finally
        {
            FormListViewModel.SearchDelay = TimeSpan.Zero;
        }
    }

    [Fact]
    public async Task Tells_empty_from_no_matches_and_clears_the_filters()
    {
        var (vm, handler) = Model(_ => FakeHandler.Json(Page(0)));
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.True(vm.IsEmpty);
        Assert.False(vm.HasNoMatches);

        vm.Status = FormListViewModel.Statuses[1];
        await WaitFor(() => handler.Paths.Count == 2 && !vm.IsLoading);
        Assert.True(vm.HasNoMatches);
        Assert.False(vm.IsEmpty);

        vm.ClearFiltersCommand.Execute(null);
        await WaitFor(() => !vm.IsLoading && handler.Paths.Count >= 3);
        Assert.Equal(("", ""), (vm.Search, vm.Status.Value));
        Assert.True(vm.IsEmpty);
    }

    [Fact]
    public async Task Shows_an_error_and_loads_again_on_refresh()
    {
        var fail = true;
        var (vm, _) = Model(_ => fail ? throw new HttpRequestException("refused") : FakeHandler.Json(Page(1, Form("Back"))));

        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Equal("Could not load the forms.", vm.Error);
        Assert.False(vm.IsEmpty);

        fail = false;
        vm.IsRefreshing = true;
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Null(vm.Error);
        Assert.False(vm.IsRefreshing);
        Assert.Equal("Back", Assert.Single(vm.Items).Name);
    }

    [Fact]
    public async Task An_error_answer_shows_the_error()
    {
        var (vm, _) = Model(_ => FakeHandler.Json("{}", HttpStatusCode.TooManyRequests));
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
    }

    [Fact]
    public async Task An_older_answer_never_replaces_a_newer_one()
    {
        var first = new TaskCompletionSource<HttpResponseMessage>();
        var calls = 0;
        var handler = new AsyncHandler(_ => ++calls == 1 ? first.Task : Task.FromResult(FakeHandler.Json(Page(1, Form("New")))));
        var vm = new FormListViewModel(new Connections(new CookieJar(new MemoryStore()), _ => handler), new MemorySettings(), Build, new FakeNavigator());

        var old = vm.LoadCommand.ExecuteAsync(null);
        await WaitFor(() => calls == 1);
        await vm.RefreshCommand.ExecuteAsync(null);
        first.SetResult(FakeHandler.Json(Page(1, Form("Old"))));
        await old;

        Assert.Equal("New", Assert.Single(vm.Items).Name);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task Opens_an_unsubmitted_form_and_loads_again_on_return()
    {
        var handler = new FakeHandler(_ => FakeHandler.Json(Page(2, Form("Open"), Form("Done", "2026-12-01T00:00:00Z", "2026-12-02T00:00:00Z"))));
        var navigator = new FakeNavigator();
        var vm = new FormListViewModel(new Connections(new CookieJar(new MemoryStore()), _ => handler), new MemorySettings(), Build, navigator);
        await vm.LoadCommand.ExecuteAsync(null);

        await vm.ReturnCommand.ExecuteAsync(null);
        await vm.OpenCommand.ExecuteAsync(vm.Items[1]);
        Assert.Empty(navigator.Opened);
        Assert.Single(handler.Paths);

        await vm.OpenCommand.ExecuteAsync(vm.Items[0]);
        var (link, title) = Assert.Single(navigator.Opened);
        Assert.Equal((Tenant, vm.Items[0].ShareToken!.Value, "Open"), (link.Tenant, link.Token, title));

        await vm.ReturnCommand.ExecuteAsync(null);
        await vm.ReturnCommand.ExecuteAsync(null);
        Assert.Equal(2, handler.Paths.Count);
    }

    private static async Task WaitFor(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    private sealed class AsyncHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => answer(request);
    }
}
