using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Live;

namespace FormBuilder.Mobile.Core.Bridge;

public sealed record ShareLink(Guid Tenant, Guid Token);

// The .NET end of Frontend/embed/src/app/bridge.ts: the survey page asks, this calls the API with
// the app's cookies and answers. The page never holds a cookie or a token, and only the
// share-token endpoints of the one form the app opened pass; everything else gets 403.
public sealed class SurveyBridge(ApiConnection api, ShareLink? link, Action<string> send, Action<string>? log = null, bool slot = false) : IDisposable
{
    internal static TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);
    // Time for a body: a photo of 5 MB takes a minute on a slow connection.
    private static TimeSpan SendTimeout(string? body) => RequestTimeout + TimeSpan.FromSeconds((body?.Length ?? 0) / 100_000);

    internal TimeSpan CloseTimeout { get; init; } = TimeSpan.FromSeconds(2);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ConcurrentDictionary<int, CancellationTokenSource> _streams = new();
    private readonly ConcurrentDictionary<string, Task<Answer>> _early = new();
    private readonly ConcurrentDictionary<int, ConcurrentDictionary<int, string>> _parts = new();
    private readonly CancellationTokenSource _life = new();
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _gate = new();
    private volatile ShareLink? _link = link;
    private bool _visible = true;
    private int _beacons;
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
        _early.Clear();
        if (FormPath is not { } form) return;
        foreach (var path in slot ? [form, form + "/commands"] : new[] { form, form + "/prior-answers", form + "/commands" })
            _early[path] = Task.Run(async () =>
            {
                await api.Session.LoadAsync().ConfigureAwait(false);
                return await RequestAsync("GET", path, null).ConfigureAwait(false);
            });
    }

    // Shows another form in the same page, for the next form of a battery. From here on only that
    // form's endpoints pass; the one before it is submitted, so it has nothing left to send.
    public void Open(ShareLink next)
    {
        _link = next;
        foreach (var id in _streams.Keys)
            if (_streams.TryRemove(id, out var stream)) stream.Cancel();
        Prefetch();
        SendOpen();
    }

    // The person signed in to see a form that was not found: the page loads it again.
    public void SignedIn()
    {
        Prefetch();
        Send(new { type = "signed-in" });
    }

    // signedIn: whether "not found" offers to sign in. A slot of a battery ends with "submitted" and waits for the next form; see TakeForm.
    private void SendOpen() =>
        Send(new { type = "open", link = _link is not { } l ? null : new { tenant = l.Tenant.ToString(), token = l.Token.ToString() }, slot, signedIn = api.Session.IsSignedIn });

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
        Send(new { type = "close" });
        try
        {
            await _closed.Task.WaitAsync(CloseTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            log?.Invoke("Bridge: the page did not answer close");
        }
        Dispose();
    }

    // Messages can overtake each other, so "closed" says how many beacons to wait for. Received is
    // enough: a beacon's request outlives the page and this bridge.
    private void CountBeacons(int received, int? expected = null)
    {
        lock (_gate)
        {
            _beacons += received;
            _expectedBeacons = expected ?? _expectedBeacons;
            if (_beacons >= _expectedBeacons) _closed.TrySetResult();
        }
    }

    public async Task HandleAsync(string raw)
    {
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
                await api.Session.LoadAsync().ConfigureAwait(false);
                SendOpen();
                // A hide sent before the page listened is lost.
                bool visible;
                lock (_gate) visible = _visible;
                if (!visible) Send(new { type = "hide" });
                break;
            case "http":
                await FetchAsync(message.GetProperty("id").GetInt32(), message.GetProperty("method").GetString()!,
                    message.GetProperty("url").GetString()!, Text(message, "body")).ConfigureAwait(false);
                break;
            case "part":
                if (Whole(message) is { } whole) await HandleAsync(whole).ConfigureAwait(false);
                break;
            case "closed":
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

    private async Task FetchAsync(int id, string method, string url, string? body)
    {
        var target = Target(url);
        if (target is null || !Allows(method, target.AbsolutePath))
        {
            log?.Invoke($"Bridge refused {method} {url}");
            Send(new { type = "http", id, status = 403, body = """{"title":"Refused by the app","detail":"The app does not pass this request."}""" });
            return;
        }
        try
        {
            var answer = await EarlyAsync(method, target.PathAndQuery).ConfigureAwait(false)
                ?? await RequestAsync(method, target.PathAndQuery, body).ConfigureAwait(false);
            Send(new { type = "http", id, status = answer.Status, body = answer.Body });
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            if (_life.IsCancellationRequested) return;
            Send(new { type = "http", id, status = 0, body = e.Message });
        }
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

    private async Task<Answer> RequestAsync(string method, string path, string? body)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        timeout.CancelAfter(SendTimeout(body));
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
        _life.Cancel();
        foreach (var stream in _streams.Values) stream.Cancel();
        _streams.Clear();
    }
}
