using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Live;
using FormBuilder.Mobile.Core.Offline;

namespace FormBuilder.Mobile.Core.Bridge;

public sealed record ShareLink(Guid Tenant, Guid Token);

// The .NET end of Frontend/embed/src/app/bridge.ts: the survey page asks, this calls the API with
// the app's cookies and answers. The page never holds a cookie or a token, and only the
// share-token endpoints of the one form the app opened pass; everything else gets 403.
public sealed class SurveyBridge(ApiConnection api, ShareLink? link, Action<string> send, Action<string>? log = null, bool slot = false, Outbox? outbox = null) : IDisposable
{
    internal static TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);
    // Time for a body: a photo of 5 MB takes a minute on a slow connection.
    // A server that did not answer just now gets less, so that a completed form is saved soon.
    internal static TimeSpan SendTimeout(string? body, bool isLost = false) => (body?.Length ?? 0) / 100_000 is var seconds && isLost && seconds == 0
        ? Reach.Patience : RequestTimeout + TimeSpan.FromSeconds(seconds);

    internal TimeSpan CloseTimeout { get; init; } = TimeSpan.FromSeconds(2);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ConcurrentDictionary<int, CancellationTokenSource> _streams = new();
    private readonly ConcurrentDictionary<string, Task<Answer>> _early = new();
    private readonly ConcurrentDictionary<int, ConcurrentDictionary<int, string>> _parts = new();
    private readonly CancellationTokenSource _life = new();
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _gate = new();
    private volatile ShareLink? _link = link;
    // The outbox leaves this form alone, and has stopped a send of it. A form that was completed here
    // and waits is the outbox's: the page only shows that it waits.
    private Task _held = Task.CompletedTask;
    private ShareLink? _holding;
    private volatile bool _isSaved;
    private bool _needsReview;
    // Of the answer to a submit that is on its way through the outbox; null when none is.
    private TaskCompletionSource<SubmitOutcome>? _settling;
    private int _through = -1;
    // What the page wants saved, by the page's own numbers: messages can overtake each other.
    private readonly Dictionary<int, JsonElement> _unsorted = [];
    private Task _saves = Task.CompletedTask;
    private int _nextSave = 1;
    private int? _expectedSaves;
    private Guid? _submitted;
    private volatile bool _closing;
    private bool _visible = true;
    private int _beacons;
    private int _disposed;
    private int? _expectedBeacons;

    // The page's own messages, for the app: "submitted" and "sign-in" here; "ready" and
    // "completed" on the sample.
    public event Action<string>? PageMessage;

    private string? FormPath => _link is not { } link ? null : $"/api/tenants/{link.Tenant}/forms/by-token/{link.Token}";

    private readonly record struct Answer(int Status, string Body);

    // Asks now for what the page asks first. A web view takes about a second to start, and then the
    // page asks for these one after the other. The first signal of the stream names the newest
    // command, so a page that got them early still loads what came after.
    public void Prefetch()
    {
        Watch();
        _early.Clear();
        if (FormPath is not { } form) return;
        foreach (var path in slot ? [form, form + "/commands"] : new[] { form, form + "/prior-answers", form + "/commands" })
            _early[path] = Task.Run(async () =>
            {
                await _held.ConfigureAwait(false);
                await LoadSessionAsync().ConfigureAwait(false);
                return await AskAsync("GET", path, null).ConfigureAwait(false);
            });
    }

    // Shows another form in the same page, for the next form of a battery. From here on only that
    // form's endpoints pass; the one before it is submitted, so it has nothing left to send.
    public void Open(ShareLink next)
    {
        ReleaseHold();
        _link = next;
        _held = Task.CompletedTask;
        _isWatched = false;
        foreach (var id in _streams.Keys)
            if (_streams.TryRemove(id, out var stream)) stream.Cancel();
        Prefetch();
        _ = SendOpenAsync();
    }

    // The person signed in to see a form that was not found: the page loads it again.
    public void SignedIn()
    {
        Prefetch();
        Send(new { type = "signed-in" });
    }

    // signedIn: whether "not found" offers to sign in. A slot of a battery ends with "submitted" and waits for the next form; see TakeForm.
    private async Task SendOpenAsync()
    {
        Watch();
        await _held.ConfigureAwait(false);
        Send(new { type = "open", link = _link is not { } l ? null : new { tenant = l.Tenant.ToString(), token = l.Token.ToString() }, slot, signedIn = api.Session.IsSignedIn, state = _isSaved ? "saved" : _needsReview ? "review" : null });
    }

    // False while the app is in the background or shows another screen: the page then sends what is
    // unsent and closes its stream. True again: it opens the stream and loads what is new.
    public void SetVisible(bool visible)
    {
        lock (_gate)
        {
            if (_visible == visible) return;
            _visible = visible;
        }
        Send(new { type = visible ? "show" : "hide" });
    }

    // Lets the page log that it closed and send its last events. Keep the web view until this
    // returns; it gives up after CloseTimeout, for a page that never loaded or hangs.
    public async Task CloseAsync()
    {
        _closing = true;
        Send(new { type = "close" });
        try
        {
            await _closed.Task.WaitAsync(CloseTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            log?.Invoke("Bridge: the page did not answer close");
            SaveRest();
        }
        Task saves;
        lock (_gate) saves = _saves;
        await saves.ConfigureAwait(false);
        Dispose();
        // From here on the outbox sends what the page could not, its last events included.
        _ = outbox?.RunAsync();
    }

    // Messages can overtake each other, so "closed" says how many beacons to wait for. Received is
    // enough: a beacon's request outlives the page and this bridge.
    private void CountBeacons(int received, int? expected = null)
    {
        lock (_gate)
        {
            _beacons += received;
            _expectedBeacons = expected ?? _expectedBeacons;
            CheckClosed();
        }
    }

    // In the lock.
    private void CheckClosed()
    {
        if (_beacons >= _expectedBeacons && _nextSave > (_expectedSaves ?? 0)) _closed.TrySetResult();
    }

    // Saves run one after the other, in the order in which the page sent them.
    private void InOrder(JsonElement message)
    {
        lock (_gate)
        {
            _unsorted[message.GetProperty("n").GetInt32()] = message;
            while (_unsorted.Remove(_nextSave, out var next))
            {
                _nextSave++;
                _saves = SaveAfterAsync(_saves, next);
            }
            CheckClosed();
        }
    }

    // The page is gone and a message before these never came. An answer saved without the one
    // before it is better than no answer.
    private void SaveRest()
    {
        lock (_gate)
        {
            foreach (var (_, message) in _unsorted.OrderBy(m => m.Key)) _saves = SaveAfterAsync(_saves, message);
            _unsorted.Clear();
        }
    }

    // `unsent`: what the page has recorded and the server not confirmed. `unsent-load`: what an
    // earlier visit left behind.
    private async Task SaveAfterAsync(Task before, JsonElement message)
    {
        await before.ConfigureAwait(false);
        await _held.ConfigureAwait(false);
        var isLoad = message.GetProperty("type").GetString() == "unsent-load";
        try
        {
            var link = message.GetProperty("link").Deserialize<ShareLink>(Json);
            if (link is null || link != _link)
            {
                log?.Invoke("Bridge refused to save for another form");
                if (isLoad) SendUnsent(message, []);
            }
            else if (isLoad)
            {
                SendUnsent(message, outbox is null ? [] : await outbox.Store.UnsentAsync(api.Server.Origin, link).ConfigureAwait(false));
            }
            // The submit holds every answer, and nothing may wait for a form that is closed.
            else if (outbox is not null && link.Token != _submitted && !_isSaved)
            {
                _through = message.GetProperty("through").GetInt32();
                await outbox.Store.SaveAsync(api.Server.Origin, link, _through,
                    StoredCommand.ListFrom(message.GetProperty("commands").GetRawText()), message.GetProperty("replace").GetBoolean()).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is FormatException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            log?.Invoke($"Bridge could not read what to save: {e.Message}");
            if (isLoad) SendUnsent(message, []);
        }
        // A slow page: its last events came after CloseAsync gave up, and the outbox has run already.
        if (Volatile.Read(ref _disposed) == 1) _ = outbox?.RunAsync();
    }

    private void SendUnsent(JsonElement asked, List<StoredCommand> commands) =>
        Send(new { type = "unsent", n = asked.GetProperty("n").GetInt32(), commands = commands.Select(c => c.ToJson()) });

    private async Task ForgetAsync(ShareLink submitted)
    {
        Task saves;
        lock (_gate)
        {
            _submitted = submitted.Token;
            saves = _saves;
        }
        await saves.ConfigureAwait(false);
        if (outbox is not null) await outbox.Store.ForgetAsync(api.Server.Origin, submitted).ConfigureAwait(false);
    }

    public async Task HandleAsync(string raw)
    {
        Watch();
        JsonElement message;
        string? type;
        try
        {
            message = JsonDocument.Parse(raw).RootElement;
            type = message.GetProperty("type").GetString();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            log?.Invoke($"Bridge: unreadable message {raw[..Math.Min(raw.Length, 200)]}");
            return;
        }
        switch (type)
        {
            case "hello":
                // A page that loaded again counts from 1.
                lock (_gate)
                {
                    _nextSave = 1;
                    _unsorted.Clear();
                }
                await LoadSessionAsync().ConfigureAwait(false);
                await SendOpenAsync().ConfigureAwait(false);
                // A hide sent before the page listened is lost.
                bool visible;
                lock (_gate) visible = _visible;
                if (!visible) Send(new { type = "hide" });
                break;
            case "http":
                await FetchAsync(message.GetProperty("id").GetInt32(), message.GetProperty("method").GetString()!,
                    message.GetProperty("url").GetString()!, Text(message, "body"),
                    message.TryGetProperty("saves", out var before) ? before.GetInt32() : 0).ConfigureAwait(false);
                break;
            case "part":
                if (Whole(message) is { } whole) await HandleAsync(whole).ConfigureAwait(false);
                break;
            case "unsent" or "unsent-load":
                InOrder(message);
                break;
            case "closed":
                lock (_gate) _expectedSaves = message.TryGetProperty("saves", out var saves) ? saves.GetInt32() : 0;
                CountBeacons(0, message.GetProperty("beacons").GetInt32());
                break;
            case "beacon":
                CountBeacons(1);
                await BeaconAsync(message.GetProperty("url").GetString()!, Text(message, "body") ?? "").ConfigureAwait(false);
                break;
            case "stream-open":
                Listen(message.GetProperty("id").GetInt32(), message.GetProperty("url").GetString()!);
                break;
            case "stream-close":
                if (_streams.TryRemove(message.GetProperty("id").GetInt32(), out var stream)) stream.Cancel();
                break;
            default:
                PageMessage?.Invoke(type ?? "");
                break;
        }
    }

    // A long message comes in parts (PART_CHARS in native.ts), in any order. The call that brings
    // the last one gets the message.
    private string? Whole(JsonElement part)
    {
        var (id, count) = (part.GetProperty("id").GetInt32(), part.GetProperty("count").GetInt32());
        var parts = _parts.GetOrAdd(id, _ => new());
        parts[part.GetProperty("index").GetInt32()] = part.GetProperty("text").GetString()!;
        if (parts.Count < count || !_parts.TryRemove(id, out _)) return null;
        return string.Concat(Enumerable.Range(0, count).Select(i => parts[i]));
    }

    // The requests of RecordedSurvey and the take page: method and path, nothing else.
    internal bool Allows(string method, string path)
    {
        if (FormPath is not { } form) return false;
        var rest = path.StartsWith(form, StringComparison.OrdinalIgnoreCase) ? path[form.Length..] : null;
        return (method, rest) switch
        {
            ("GET", "" or "/prior-answers" or "/commands") => true,
            ("POST", "/commands") => true,
            ("PATCH", "/submit") => true,
            _ => false,
        };
    }

    private async Task FetchAsync(int id, string method, string url, string? body, int saves)
    {
        var target = Target(url);
        if (target is null || !Allows(method, target.AbsolutePath))
        {
            log?.Invoke($"Bridge refused {method} {url}");
            Send(new { type = "http", id, status = 403, body = """{"title":"Refused by the app","detail":"The app does not pass this request."}""" });
            return;
        }
        if (method == "PATCH" && outbox is not null && _link is { } completed && await SubmitAsync(completed, id, target.PathAndQuery, body ?? "{}", saves).ConfigureAwait(false)) return;
        try
        {
            var answer = await EarlyAsync(method, target.PathAndQuery).ConfigureAwait(false)
                ?? await AskAsync(method, target.PathAndQuery, body).ConfigureAwait(false);
            // Before the page hears of it: it may then close at once.
            if (method == "PATCH" && answer.Status is >= 200 and < 300 && _link is { } submitted) await ForgetAsync(submitted).ConfigureAwait(false);
            Send(new { type = "http", id, status = answer.Status, body = answer.Body });
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            if (_life.IsCancellationRequested) return;
            Send(new { type = "http", id, status = 0, body = e.Message });
        }
    }

    private bool _isWatched;

    // Once per form: takes it from the outbox, or finds that the outbox has it for good.
    private void Watch()
    {
        if (_isWatched || outbox is null || _link is not { } link || Volatile.Read(ref _disposed) == 1) return;
        _isWatched = true;
        outbox.Settled -= OnSettled;
        outbox.Settled += OnSettled;
        _held = HoldAsync(link);
    }

    private async Task HoldAsync(ShareLink link)
    {
        lock (_gate) _holding = link;
        await outbox!.HoldAsync(link).ConfigureAwait(false);
        var submit = await outbox.Store.SubmitAsync(api.Server.Origin, link).ConfigureAwait(false);
        (_through, _needsReview, _isSaved) = (-1, submit is { NeedsReview: true }, submit is { IsWaiting: true });
        if (!_isSaved && Volatile.Read(ref _disposed) == 0) return;
        ReleaseHold();
        _ = outbox.RunAsync();
    }

    private void ReleaseHold()
    {
        ShareLink? held;
        lock (_gate) (held, _holding) = (_holding, null);
        if (held is not null) outbox?.Release(held);
    }

    // The page completed the form. False when the ordinary request has to try it: the store does not
    // work. With commands that did not get through, or without the server, the submit is saved, and
    // the outbox sends both in their order.
    private async Task<bool> SubmitAsync(ShareLink link, int id, string path, string body, int saves)
    {
        var store = outbox!.Store;
        await SavedUpToAsync(saves).ConfigureAwait(false);
        var unsent = await store.UnsentAsync(api.Server.Origin, link).ConfigureAwait(false);
        if (store.Failed) return false;
        if (unsent.Count == 0 && !api.Reach.IsLost)
        {
            try
            {
                var answer = await RequestAsync("PATCH", path, body).ConfigureAwait(false);
                if (!Reach.IsLost(answer.Status))
                {
                    // Before the page hears of it: it may then close at once.
                    if (answer.Status is >= 200 and < 300) await ForgetAsync(link).ConfigureAwait(false);
                    Send(new { type = "http", id, status = answer.Status, body = answer.Body });
                    return true;
                }
            }
            catch (Exception e) when (Reach.IsLost(e))
            {
                log?.Invoke($"Bridge: the submit got no answer: {e.Message}");
            }
        }

        if (!await store.SaveSubmitAsync(api.Server.Origin, link, body, _through).ConfigureAwait(false)) return false;
        var settling = new TaskCompletionSource<SubmitOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate) (_settling, _isSaved) = (settling, true);
        ReleaseHold();
        await Task.WhenAny(settling.Task, outbox.RunAsync(), Task.Delay(Reach.Patience)).ConfigureAwait(false);
        lock (_gate) _settling = null;
        if (!settling.Task.IsCompleted) Send(new { type = "http", id, status = 202, body = """{"savedOnPhone":true}""" });
        else if (await settling.Task.ConfigureAwait(false) is SubmitOutcome.Sent) Send(new { type = "http", id, status = 200, body = "{}" });
        // The page starts the form again, so nobody waits for this answer.
        else GoOn(link);
        return true;
    }

    // Messages can overtake each other, and the submit must not leave without the last command.
    private async Task SavedUpToAsync(int count)
    {
        for (var waited = TimeSpan.Zero; waited < CloseTimeout; waited += TimeSpan.FromMilliseconds(20))
        {
            lock (_gate)
                if (_nextSave > count) break;
            await Task.Delay(20).ConfigureAwait(false);
        }
        Task saved;
        lock (_gate) saved = _saves;
        await saved.ConfigureAwait(false);
    }

    private void OnSettled(ShareLink link, SubmitOutcome outcome)
    {
        lock (_gate)
        {
            if (link != _link || !_isSaved) return;
            if (outcome is SubmitOutcome.Sent) (_submitted, _isSaved) = (link.Token, false);
            if (_settling?.TrySetResult(outcome) ?? false) return;
        }
        if (outcome is SubmitOutcome.Sent) Send(new { type = "submit", state = "sent" });
        else GoOn(link);
    }

    // The form is the person's again: others changed it first, or the server refused it.
    private void GoOn(ShareLink link)
    {
        if (link != _link || _life.IsCancellationRequested) return;
        _isWatched = false;
        Prefetch();
        _ = Task.Run(async () =>
        {
            await _held.ConfigureAwait(false);
            Send(new { type = "submit", state = _needsReview ? "review" : null });
        });
    }

    // An early answer serves one request; a later one wants the state of its own moment. One that
    // did not get through counts as not asked.
    private async Task<Answer?> EarlyAsync(string method, string path)
    {
        if (method != "GET" || !_early.TryRemove(path, out var early)) return null;
        try
        {
            return await early.ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !_life.IsCancellationRequested)
        {
            return null;
        }
    }

    // Asks the server. When it is out of reach, the form, its log and the prior answers (none for a
    // visitor) come from this phone. The page then goes on as after a lost connection.
    private async Task<Answer> AskAsync(string method, string path, string? body)
    {
        var (link, form) = (_link, FormPath);
        if (method != "GET" || outbox is null || link is null || !path.StartsWith(form!, StringComparison.OrdinalIgnoreCase))
            return await RequestAsync(method, path, body).ConfigureAwait(false);
        var rest = path[form!.Length..];
        var asking = RequestAsync(method, path, body);
        try
        {
            var answer = rest is "" or "/commands" or "/prior-answers" && await IsSavedAsync(link).ConfigureAwait(false)
                ? await asking.WaitAsync(Reach.Patience, _life.Token).ConfigureAwait(false)
                : await asking.ConfigureAwait(false);
            if (Reach.IsLost(answer.Status) && await SavedAsync(link, rest).ConfigureAwait(false) is { } instead) return instead;
            if (answer.Status == 200 && rest == "") await ReadFormAsync(link, answer.Body).ConfigureAwait(false);
            if (answer.Status == 200 && After(rest) is { } after)
                // Before the page hears of them: it may then confirm commands that follow these.
                await outbox.Store.AddStoredAsync(api.Server.Origin, link, answer.Body, after).ConfigureAwait(false);
            return answer;
        }
        catch (Exception e) when (Reach.IsLost(e) && !_life.IsCancellationRequested)
        {
            // Nobody waits for it any more, and its failure is no news.
            _ = asking.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
            if (await SavedAsync(link, rest).ConfigureAwait(false) is not { } saved) throw;
            log?.Invoke($"Bridge: {rest} from this phone: {e.Message}");
            api.Reach.Report(true);
            return saved;
        }
    }

    private async Task ReadFormAsync(ShareLink link, string body)
    {
        var form = JsonNode.Parse(body) as JsonObject;
        if (_needsReview && form?["submittedAt"] is not null)
            // Someone else submitted it meanwhile: there is nothing to complete again.
            await outbox!.Store.DiscardAsync(api.Server.Origin, link).ConfigureAwait(false);
        else if (form?["formType"]?["title"] is { } title)
            await outbox!.Store.SetNameAsync(api.Server.Origin, link, (string?)form["name"] ?? "", (string)title!).ConfigureAwait(false);
    }

    // The last command that a request for the log names, -1 when it asks for all of them.
    private static int? After(string rest) =>
        rest == "/commands" ? -1
        : rest.StartsWith("/commands?after=", StringComparison.Ordinal) && int.TryParse(rest["/commands?after=".Length..], out var after) ? after
        : null;

    private Task<bool> IsSavedAsync(ShareLink link) => outbox!.Store.HasFormAsync(api.Server.Origin, link);

    private async Task<Answer?> SavedAsync(ShareLink link, string rest)
    {
        var body = rest switch
        {
            "" => await outbox!.Store.SavedFormAsync(api.Server.Origin, link).ConfigureAwait(false),
            "/commands" => await outbox!.Store.SavedCommandsAsync(api.Server.Origin, link).ConfigureAwait(false),
            "/prior-answers" when await IsSavedAsync(link).ConfigureAwait(false) => """{"answers":{}}""",
            _ => null,
        };
        return body is null ? null : new(200, body);
    }

    // The session decides only whether "not found" offers to sign in, so a saved form does not wait for it.
    private async Task LoadSessionAsync()
    {
        var loading = api.Session.LoadAsync();
        if (outbox is not null && _link is { } link && await IsSavedAsync(link).ConfigureAwait(false))
            await loading.WaitAsync(Reach.Patience).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        else await loading.ConfigureAwait(false);
    }

    private async Task<Answer> RequestAsync(string method, string path, string? body)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        timeout.CancelAfter(SendTimeout(body, api.Reach.IsLost));
        using var lost = api.Reach.CancelWhenLost(timeout, SendTimeout(body, isLost: true));
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await api.Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        // The answer has begun. A log with photos is long.
        timeout.CancelAfter(4 * RequestTimeout);
        return new((int)response.StatusCode, await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
    }

    // The page may be gone by now; the app is not, so this is an ordinary POST.
    private async Task BeaconAsync(string url, string body)
    {
        var target = Target(url);
        if (target is null || !Allows("POST", target.AbsolutePath) || !target.AbsolutePath.EndsWith("/commands", StringComparison.Ordinal))
        {
            log?.Invoke($"Bridge refused beacon {url}");
            return;
        }
        // Saved, and the outbox sends it after the close. Two at once would only repeat each other.
        if ((_closing || _isSaved) && outbox is { Store.Failed: false }) return;
        try
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var cancel = new CancellationTokenSource(SendTimeout(body));
            using var _ = await api.Http.PostAsync(target.PathAndQuery, content, cancel.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            log?.Invoke($"Bridge beacon failed: {e.Message}");
        }
    }

    private void Listen(int id, string url)
    {
        var target = Target(url);
        if (FormPath is not { } form || target is null || !string.Equals(target.AbsolutePath, form + "/commands/stream", StringComparison.OrdinalIgnoreCase))
        {
            log?.Invoke($"Bridge refused stream {url}");
            Send(new { type = "stream-closed", id });
            return;
        }
        var cancel = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        _streams[id] = cancel;
        _ = Task.Run(async () =>
        {
            try
            {
                await foreach (var signal in FormSignals.ReadAsync(api.Http, target.AbsolutePath, cancel.Token).ConfigureAwait(false))
                    Send(new { type = "signal", id, seq = signal.Seq, submitted = signal.Submitted });
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
            {
            }
            // Ended by the server, an error or the network: the page opens it again on its next refresh.
            if (_streams.TryRemove(id, out _) && !_life.IsCancellationRequested) Send(new { type = "stream-closed", id });
            cancel.Dispose();
        });
    }

    // A path on the app's server; the page's own origin (https://0.0.0.1) means nothing here.
    private static Uri? Target(string url) =>
        Uri.TryCreate(new Uri("https://page.invalid"), url, out var uri) && uri.Host == "page.invalid" ? uri : null;

    private static string? Text(JsonElement message, string name) =>
        message.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private void Send(object message) => send(JsonSerializer.Serialize(message, Json));

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        if (outbox is not null) outbox.Settled -= OnSettled;
        ReleaseHold();
        _life.Cancel();
        foreach (var stream in _streams.Values) stream.Cancel();
        _streams.Clear();
    }
}
