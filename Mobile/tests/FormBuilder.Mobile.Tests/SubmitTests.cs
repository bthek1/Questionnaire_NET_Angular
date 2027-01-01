using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Bridge;
using FormBuilder.Mobile.Core.Offline;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Tests;

// Reach.Patience is one for all tests, and these classes change it.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PatienceCollection
{
    public const string Name = "patience";
}

// A form that is completed while the server is out of reach.
[Collection(PatienceCollection.Name)]
public class SubmitTests
{
    private static readonly ShareLink Link = new(Guid.NewGuid(), Guid.NewGuid());
    private static readonly string Form = $"/api/tenants/{Link.Tenant}/forms/by-token/{Link.Token}";
    private const string Body = """{"answers":{"name":"Ann","ok":true},"metrics":{"score":3}}""";

    private static StoredCommand Cmd(int seq, string command, JsonObject? payload = null, int at = 0) => new(seq, $"2026-01-01T00:{at:00}:{seq:00}.000Z", command, payload ?? []);
    private static StoredCommand Set(int seq, string name, JsonNode value, int at = 0) => Cmd(seq, "ChangeAnswer", new() { ["name"] = name, ["title"] = $"The {name}", ["value"] = value }, at);
    private static StoredCommand[] Completed => [Cmd(0, "StartForm", new() { ["data"] = new JsonObject() }), Set(1, "name", "Ann"), Set(2, "ok", true), Cmd(3, "CompleteForm")];

    private static async Task<List<SubmitOutcome>> Complete(FakePhone phone, params StoredCommand[] commands)
    {
        var settled = new List<SubmitOutcome>();
        phone.Outbox.Settled += (link, outcome) => { if (link == Link) settled.Add(outcome); };
        await phone.Save(Link, commands);
        await phone.Store.SaveSubmitAsync(FakePhone.Server, Link, Body, -1);
        return settled;
    }

    private static Task<List<UnsentForm>> Waiting(FakePhone phone) => phone.Store.UnsentFormsAsync(FakePhone.Server);

    [Fact]
    public async Task It_waits_through_a_kill_and_is_sent_once_in_order()
    {
        var forms = new FakeForms { Offline = true };
        using var phone = new FakePhone(forms);
        await Complete(phone, Completed);
        phone.Start();
        await phone.Outbox.RunAsync();
        Assert.Equal([(true, (string?)null, 4)], (await Waiting(phone)).Select(f => (f.IsCompleted, f.Problem, f.Count)));

        forms.Offline = false;
        await phone.Outbox.RunAsync();
        await phone.Outbox.RunAsync();
        Assert.Equal(["StartForm", "ChangeAnswer", "ChangeAnswer", "CompleteForm"], forms.Logs[Link.Token].Select(c => c.Command));
        Assert.Equal([Body], forms.Submits);
        Assert.Empty(await Waiting(phone));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    public async Task A_lost_response_sends_nothing_twice(int commands, int submits)
    {
        var forms = new FakeForms { LoseResponses = commands, LoseSubmits = submits };
        using var phone = new FakePhone(forms);
        var settled = await Complete(phone, Completed);
        for (var i = 0; i < 3; i++) await phone.Outbox.RunAsync();
        Assert.Equal([0, 1, 2, 3], forms.Logs[Link.Token].Select(c => c.Seq));
        Assert.Single(forms.Submits);
        Assert.Equal([SubmitOutcome.Sent], settled);
        Assert.Empty(await Waiting(phone));
    }

    [Fact]
    public async Task Answers_of_others_that_came_first_ask_for_a_review()
    {
        var forms = new FakeForms();
        using var phone = new FakePhone(forms);
        forms.Logs[Link.Token] = [Completed[0], Set(1, "other", 1, at: 5)];
        var settled = await Complete(phone, Completed);
        await phone.Outbox.RunAsync();

        Assert.Equal([SubmitOutcome.Review], settled);
        Assert.Empty(forms.Submits);
        // The answers are there, and the form is still open.
        Assert.Equal(["other", "name", "ok"], forms.Logs[Link.Token].Skip(1).Select(c => (string)c.Payload["name"]!));
        Assert.Equal([(true, OfflineStore.ReviewText, 0)], (await Waiting(phone)).Select(f => (f.NeedsReview, f.Problem, f.Count)));

        // It stays so until the person completes the form again.
        await phone.Outbox.RunAsync();
        Assert.True((await Waiting(phone)).Single().NeedsReview);
        await phone.Store.SaveSubmitAsync(FakePhone.Server, Link, Body, 3);
        await phone.Outbox.RunAsync();
        Assert.Single(forms.Submits);
        Assert.Empty(await Waiting(phone));
    }

    [Fact]
    public async Task Answers_of_others_after_the_log_was_sent_ask_for_a_review_too()
    {
        var forms = new FakeForms();
        using var phone = new FakePhone(forms);
        var settled = await Complete(phone, Completed);
        await phone.Store.SaveAsync(FakePhone.Server, Link, 3, []);
        forms.Logs[Link.Token] = [.. Completed, Set(4, "name", "Bob", at: 5)];
        await phone.Store.SetThroughAsync(FakePhone.Server, Link, 3);
        await phone.Outbox.RunAsync();
        Assert.Equal([SubmitOutcome.Review], settled);
        Assert.Empty(forms.Submits);
    }

    [Fact]
    public async Task Someone_who_only_looked_changes_nothing()
    {
        var forms = new FakeForms();
        using var phone = new FakePhone(forms);
        forms.Logs[Link.Token] = [Cmd(0, "StartForm", new() { ["data"] = new JsonObject() }, at: 5), Cmd(1, "ChangePage", new() { ["pageNo"] = 1 }, at: 5), Cmd(2, "CloseForm", at: 5)];
        var settled = await Complete(phone, Completed);
        await phone.Outbox.RunAsync();
        Assert.Equal([SubmitOutcome.Sent], settled);
        Assert.Equal(Enumerable.Range(0, 7), forms.Logs[Link.Token].Select(c => c.Seq));
    }

    [Theory]
    [InlineData(true, Outbox.AlreadySubmitted)]
    [InlineData(false, Outbox.NotFound)]
    public async Task What_the_server_refuses_stays_to_be_read_and_deleted(bool submitted, string reason)
    {
        var forms = new FakeForms();
        using var phone = new FakePhone(forms);
        if (submitted)
        {
            forms.Logs[Link.Token] = [Completed[0], Cmd(1, "CompleteForm", at: 5)];
            forms.Submitted.Add(Link.Token);
        }
        else forms.Gone.Add(Link.Token);
        var settled = await Complete(phone, Completed);
        await phone.Outbox.RunAsync();
        Assert.Equal([SubmitOutcome.Refused], settled);
        Assert.Empty(forms.Submits);

        var form = (await Waiting(phone)).Single();
        Assert.Equal((reason, 4, false), (form.Problem, form.Count, form.NeedsReview));
        var model = new KeptAnswersViewModel(new(new CookieJar(new MemoryStore()), _ => new FakeHandler(forms.Answer)), new MemorySettings(), new(FakePhone.Server.ToString(), true), phone.Store, new FakeNavigator());
        await model.ShowAsync(new(form));
        Assert.Equal(reason, model.Reason);
        Assert.Equal([("The name", "Ann"), ("The ok", "Yes")], model.Answers.Select(a => (a.Question, a.Value)));
        await model.DeleteAsync();
        Assert.Empty(await Waiting(phone));
        Assert.Empty(await phone.Unsent(Link));
    }

    [Fact]
    public async Task A_form_that_closed_without_an_answer_asks_for_nothing()
    {
        var forms = new FakeForms();
        using var phone = new FakePhone(forms);
        forms.Submitted.Add(Link.Token);
        await phone.Save(Link, Cmd(4, "CloseForm"));
        await phone.Outbox.RunAsync();
        Assert.Empty(await Waiting(phone));
    }

    [Fact]
    public async Task A_form_that_is_not_among_the_saved_ones_keeps_its_name()
    {
        using var phone = new FakePhone(new());
        await phone.Save(Link, Completed);
        await phone.Store.SetNameAsync(FakePhone.Server, Link, "", "Mood");
        Assert.Equal("Mood", new UnsentRow((await Waiting(phone)).Single()).Name);
        await phone.Store.SetNameAsync(FakePhone.Server, Link, "Ann's", "Mood");
        Assert.Equal("Ann's", new UnsentRow((await Waiting(phone)).Single()).Name);
    }

    [Fact]
    public async Task Commands_that_are_too_large_do_not_stop_the_submit()
    {
        var forms = new FakeForms { Refuse = FakeHandler.Json("{\"detail\":\"Too large.\"}", HttpStatusCode.RequestEntityTooLarge) };
        using var phone = new FakePhone(forms);
        var settled = await Complete(phone, Completed);
        await phone.Outbox.RunAsync();
        Assert.Equal([SubmitOutcome.Sent], settled);
        Assert.Equal([Body], forms.Submits);
        Assert.Empty(await Waiting(phone));
    }

    [Fact]
    public async Task Every_kind_of_answer_is_written_for_people()
    {
        using var phone = new FakePhone(new());
        await phone.Save(Link, Set(0, "a", "x"), Set(1, "a", "y"), Set(2, "files", new JsonArray(new JsonObject { ["name"] = "cat.png", ["content"] = "data:abc" })),
            Set(3, "list", new JsonArray(1, "two")), Set(4, "sign", "data:image/png;base64,xx"), Set(5, "town", new JsonObject { ["zip"] = 1000 }), Set(6, "none", null!));
        Assert.Equal(["The a: y", "The files: cat.png", "The list: 1, two", "The sign: (picture)", "The town: zip: 1000", "The none: (empty)"],
            (await phone.Store.KeptAnswersAsync(FakePhone.Server, Link)).Select(a => $"{a.Question}: {a.Value}"));
    }

    // The page.

    private sealed class Page : IDisposable
    {
        private readonly List<JsonElement> _sent = [];
        private int _saves;
        public SurveyBridge Bridge { get; }

        public Page(FakePhone phone, bool slot = false) =>
            Bridge = new(phone.Api, Link, m => { lock (_sent) _sent.Add(JsonDocument.Parse(m).RootElement); }, phone.Log.Add, slot, phone.Outbox) { CloseTimeout = TimeSpan.FromMilliseconds(500) };

        public Task Say(object message) => Bridge.HandleAsync(JsonSerializer.Serialize(message, JsonSerializerOptions.Web));

        public Task Save(int through, params StoredCommand[] commands) =>
            Say(new { type = "unsent", n = ++_saves, link = Link, through, replace = false, commands = commands.Select(c => c.ToJson()) });

        public Task Submit(int id = 1) => Say(new { type = "http", id, method = "PATCH", url = Form + "/submit", body = Body, saves = _saves });

        public JsonElement? Last(string type)
        {
            lock (_sent) return _sent.LastOrDefault(m => m.GetProperty("type").GetString() == type) is { ValueKind: JsonValueKind.Object } found ? found : null;
        }

        public string? State(string type) => Last(type)?.GetProperty("state").GetString();
        public int? Status => Last("http")?.GetProperty("status").GetInt32();

        public async Task Until(Func<bool> done)
        {
            for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
            Assert.True(done());
        }

        public void Dispose() => Bridge.Dispose();
    }

    [Fact]
    public async Task Offline_the_page_hears_that_it_is_saved_and_later_that_it_was_sent()
    {
        var forms = new FakeForms { Offline = true };
        using var phone = new FakePhone(forms);
        using var page = new Page(phone);
        await page.Say(new { type = "hello" });
        await page.Save(-1, Completed);
        await page.Submit();
        Assert.Equal((202, """{"savedOnPhone":true}"""), (page.Status, page.Last("http")?.GetProperty("body").GetString()));
        // The survey goes away and sends its queue once more. It would arrive beside the outbox.
        forms.Offline = false;
        await page.Say(new { type = "beacon", url = Form + "/commands", body = "{\"commands\":[]}" });
        Assert.Empty(forms.Batches);

        await phone.Outbox.RunAsync();
        await page.Until(() => page.State("submit") == "sent");
        Assert.Single(forms.Submits);
    }

    [Fact]
    public async Task A_saved_form_opens_as_saved_and_cannot_be_completed_twice()
    {
        var forms = new FakeForms { Offline = true };
        using var phone = new FakePhone(forms);
        await Complete(phone, Completed);
        using (var page = new Page(phone))
        {
            await page.Say(new { type = "hello" });
            Assert.Equal("saved", page.State("open"));
            // The outbox still has it, although it is open.
            forms.Offline = false;
            await phone.Outbox.RunAsync();
            await page.Until(() => page.State("submit") == "sent");
        }
        Assert.Single(forms.Submits);
    }

    [Fact]
    public async Task A_request_that_hangs_when_the_network_goes_away_gives_up_soon()
    {
        var patience = Reach.Patience;
        Reach.Patience = TimeSpan.FromMilliseconds(50);
        try
        {
            using var phone = new FakePhone(new());
            var api = new ApiConnection(ServerAddress.Parse(FakePhone.Server.ToString(), true), new CookieJar(new MemoryStore()), _ => new SilentHandler());
            var sent = new List<string>();
            using var bridge = new SurveyBridge(api, Link, sent.Add);
            var asking = bridge.HandleAsync(JsonSerializer.Serialize(new { type = "http", id = 1, method = "POST", url = Form + "/commands", body = "{}" }));
            Assert.False(asking.IsCompleted);
            api.Reach.Report(true);
            await asking.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Contains("\"status\":0", sent.Single());
        }
        finally
        {
            Reach.Patience = patience;
        }
    }

    private sealed class SilentHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            await Task.Delay(Timeout.Infinite, cancel);
            throw new InvalidOperationException();
        }
    }

    [Fact]
    public async Task With_the_server_a_submit_goes_straight_through()
    {
        var forms = new FakeForms();
        using var phone = new FakePhone(forms);
        using var page = new Page(phone);
        await page.Say(new { type = "hello" });
        await page.Submit();
        Assert.Equal(200, page.Status);
        Assert.Empty(await Waiting(phone));
    }

    [Fact]
    public async Task Commands_that_did_not_get_through_go_before_the_submit()
    {
        var forms = new FakeForms();
        using var phone = new FakePhone(forms);
        using var page = new Page(phone);
        await page.Say(new { type = "hello" });
        await page.Save(-1, Completed);
        await page.Submit();
        Assert.Equal(200, page.Status);
        Assert.Equal(4, forms.Logs[Link.Token].Count);
        Assert.Single(forms.Submits);
    }

    [Fact]
    public async Task A_submit_whose_answer_was_lost_counts_as_sent()
    {
        var forms = new FakeForms { LoseSubmits = 1 };
        using var phone = new FakePhone(forms);
        await phone.Save(Link, Completed);
        await phone.Outbox.RunAsync();
        using var page = new Page(phone);
        await page.Say(new { type = "hello" });
        await page.Save(3);
        await page.Submit();
        Assert.Equal(200, page.Status);
        Assert.Single(forms.Submits);
    }

    [Fact]
    public async Task After_the_answers_of_others_the_page_opens_the_form_again()
    {
        var forms = new FakeForms { Offline = true };
        using var phone = new FakePhone(forms);
        using var page = new Page(phone);
        await page.Say(new { type = "hello" });
        await page.Save(-1, Completed);
        await page.Submit();
        forms.Logs[Link.Token] = [Completed[0], Set(1, "other", 1, at: 5)];
        forms.Offline = false;
        await phone.Outbox.RunAsync();
        await page.Until(() => page.State("submit") == "review");

        // The page has the form again: the outbox leaves it alone, and saves count.
        await page.Save(4, Set(5, "name", "Ann B", at: 9));
        await phone.Outbox.RunAsync();
        Assert.Equal([5], (await phone.Unsent(Link)).Select(c => c.Seq));
        await page.Save(4, Cmd(6, "CompleteForm", at: 9));
        await page.Submit(2);
        Assert.Equal(200, page.Status);
        Assert.Single(forms.Submits);
        Assert.Empty(await Waiting(phone));
    }

    [Fact]
    public async Task A_form_that_others_submitted_needs_no_review_any_more()
    {
        var forms = new FakeForms();
        using var phone = new FakePhone(forms);
        await Complete(phone);
        await phone.Store.SetReviewAsync(FakePhone.Server, Link);
        forms.Submitted.Add(Link.Token);
        using var page = new Page(phone);
        await page.Say(new { type = "hello" });
        Assert.Equal("review", page.State("open"));
        await page.Say(new { type = "http", id = 1, method = "GET", url = Form });
        Assert.Empty(await Waiting(phone));
    }
}
