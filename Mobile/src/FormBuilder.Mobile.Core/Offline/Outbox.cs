using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Bridge;

namespace FormBuilder.Mobile.Core.Offline;

public enum SubmitOutcome { Sent, Review, Refused }

// Sends the unsent commands of forms that are not open. An open form sends its own (CommandBuffer
// in the survey page), so SurveyBridge holds the form here until its page is closed: two senders
// would number the same commands apart.
public sealed class Outbox(Connections connections, ISettings settings, BuildInfo build, OfflineStore store, Action<string>? log = null, TimeProvider? time = null)
{
    // Of the server: RespondentLimits, and BATCH_CHARS in command-buffer.ts.
    private const int BatchSize = 500;
    private const int BatchChars = 8 * 1024 * 1024;
    // Each merge needs another person to write first, so a few are plenty.
    private const int MaxMerges = 5;

    public const string AlreadySubmitted = "Someone else submitted this form.";
    public const string NotFound = "This form was removed or is private.";

    private readonly ConcurrentDictionary<Guid, int> _held = new();
    // Who the server refused a form in this run of the app. The same person gets the same answer, and
    // the commands can hold megabytes. Signing in, or opening the form again, can change it.
    private readonly ConcurrentDictionary<Guid, Guid> _refused = new();
    private readonly SemaphoreSlim _sending = new(1, 1);
    private readonly Lock _gate = new();
    private (Guid Token, CancellationTokenSource Cancel)? _current;
    private Task? _running;
    private bool _again;

    // The network is often reported before the server can be reached, and a server can be down with
    // no event when it is back. So a run that got no answer tries again, less and less often.
    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LastRetry = TimeSpan.FromMinutes(1);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private TimeSpan _wait = FirstRetry;
    private ITimer? _retry;

    public OfflineStore Store => store;

    // What came of a completed form, after the server answered. On a background thread, with no send
    // of the form running.
    public event Action<ShareLink, SubmitOutcome>? Settled;

    // Stops a send of this form that is running, and starts none until Release. The server may
    // have taken what the stopped send held; whoever sends next then finds it there.
    public async Task HoldAsync(ShareLink link)
    {
        lock (_gate)
        {
            _held.AddOrUpdate(link.Token, 1, (_, n) => n + 1);
            if (_current is { } current && current.Token == link.Token) current.Cancel.Cancel();
            else return;
        }
        await _sending.WaitAsync().ConfigureAwait(false);
        _sending.Release();
    }

    public void Release(ShareLink link)
    {
        _refused.TryRemove(link.Token, out _);
        lock (_gate)
        {
            if (_held.AddOrUpdate(link.Token, 0, (_, n) => n - 1) <= 0) _held.TryRemove(link.Token, out _);
        }
    }

    // Sends what waits, form by form. A call during a run makes it go round once more, for a form
    // that was closed in the meantime. Never throws.
    public Task RunAsync()
    {
        lock (_gate) _wait = FirstRetry;
        return StartAsync();
    }

    private Task StartAsync()
    {
        lock (_gate)
        {
            _retry?.Dispose();
            _retry = null;
            _again = true;
            return _running is { IsCompleted: false } ? _running : _running = Task.Run(RunAllAsync);
        }
    }

    private async Task RunAllAsync()
    {
        while (true)
        {
            lock (_gate)
            {
                if (!_again)
                {
                    // In the lock, so that a call from now on starts a new run.
                    _running = null;
                    return;
                }
                _again = false;
            }
            try
            {
                var api = connections.Saved(settings, build);
                await api.Session.LoadAsync().ConfigureAwait(false);
                foreach (var form in await store.UnsentFormsAsync(api.Server.Origin).ConfigureAwait(false))
                {
                    if (_refused.TryGetValue(form.Link.Token, out var user) && user == UserOf(api)) continue;
                    // Only the person can go on with it.
                    if (form.NeedsReview && form.Count == 0) continue;
                    if (await SendAsync(api, form.Link).ConfigureAwait(false)) continue;
                    RetryLater();
                    break;
                }
            }
            catch (Exception e)
            {
                log?.Invoke($"Outbox: {e.Message}");
            }
        }
    }

    private static Guid UserOf(ApiConnection api) => api.Session.User?.Id ?? Guid.Empty;

    private void RetryLater()
    {
        lock (_gate)
        {
            _retry?.Dispose();
            _retry = _time.CreateTimer(_ => _ = StartAsync(), null, _wait, Timeout.InfiniteTimeSpan);
            _wait = _wait * 2 < LastRetry ? _wait * 2 : LastRetry;
        }
    }

    // False when the server did not answer, so the other forms need not try.
    private async Task<bool> SendAsync(ApiConnection api, ShareLink link)
    {
        using var cancel = new CancellationTokenSource();
        SubmitOutcome? outcome = null;
        await _sending.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (_gate)
            {
                if (_held.ContainsKey(link.Token)) return true;
                _current = (link.Token, cancel);
            }
            var submit = await store.SubmitAsync(api.Server.Origin, link).ConfigureAwait(false);
            var problem = await SendAllAsync(api, link, submit, cancel.Token).ConfigureAwait(false);
            if (problem is not null) _refused[link.Token] = UserOf(api);
            // Someone else submitted the form while it was open here, say. Nothing of the person is lost.
            if (problem is AlreadySubmitted or NotFound && (await store.KeptAnswersAsync(api.Server.Origin, link).ConfigureAwait(false)).Count == 0)
            {
                if (submit is not null) outcome = SubmitOutcome.Refused;
                await store.DiscardAsync(api.Server.Origin, link).ConfigureAwait(false);
                return true;
            }
            if (submit?.Body is not null)
                outcome = problem is not null ? SubmitOutcome.Refused : await store.SubmitAsync(api.Server.Origin, link).ConfigureAwait(false) is null ? SubmitOutcome.Sent : SubmitOutcome.Review;
            await store.SetProblemAsync(api.Server.Origin, link, problem).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            log?.Invoke($"Outbox: {e.Message}");
            return false;
        }
        finally
        {
            lock (_gate) _current = null;
            _sending.Release();
            if (outcome is { } settled) Settled?.Invoke(link, settled);
        }
    }

    // Null when the server has everything, else why it takes no more. The commands then stay.
    private async Task<string?> SendAllAsync(ApiConnection api, ShareLink link, SavedSubmit? submit, CancellationToken cancel)
    {
        var through = submit?.Through ?? -1;
        var server = api.Server.Origin;
        var form = $"/api/tenants/{link.Tenant}/forms/by-token/{link.Token}";
        for (var merges = 0; await store.UnsentAsync(server, link).ConfigureAwait(false) is { Count: > 0 } unsent;)
        {
            var batch = Batch(unsent);
            var body = new JsonObject { ["commands"] = new JsonArray([.. batch.Select(c => c.ToJson())]) }.ToJsonString();
            var (status, text) = await RequestAsync(api, HttpMethod.Post, form + "/commands", body, cancel).ConfigureAwait(false);
            if ((int)status is >= 200 and < 300)
            {
                await store.SaveAsync(server, link, batch[^1].Seq, []).ConfigureAwait(false);
                // Nothing was forgotten, so going on would send the same batch for ever.
                if (store.Failed) return null;
                if (submit is not null) await store.SetThroughAsync(server, link, through = batch[^1].Seq).ConfigureAwait(false);
                continue;
            }
            if (status == HttpStatusCode.NotFound) return NotFound;
            if (status != HttpStatusCode.Conflict)
            {
                // Refused for good: the same commands get the same answer.
                if (status is not (HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge)) throw new HttpRequestException($"The server answered {(int)status}.");
                // The submit holds every answer, also those that the log cannot take.
                if (submit?.Body is not null) break;
                return Message(text, status);
            }
            var (found, state) = await RequestAsync(api, HttpMethod.Get, form, null, cancel).ConfigureAwait(false);
            if (found == HttpStatusCode.NotFound) return NotFound;
            if (found == HttpStatusCode.OK && JsonNode.Parse(state)?["submittedAt"] is not null)
                return submit?.Body is not null && await IsOursAsync(api, form, cancel).ConfigureAwait(false) ? await SentAsync(server, link).ConfigureAwait(false) : AlreadySubmitted;
            if (merges++ == MaxMerges) throw new HttpRequestException("Other people keep changing this form.");

            // Commands go out in order, so everything before the first unsent one is stored.
            var known = unsent[0].Seq - 1;
            var (listed, stored) = await RequestAsync(api, HttpMethod.Get, $"{form}/commands?after={known}", null, cancel).ConfigureAwait(false);
            if (listed != HttpStatusCode.OK) throw new HttpRequestException($"The server answered {(int)listed}.");
            await store.AddStoredAsync(server, link, stored, known).ConfigureAwait(false);
            var incoming = StoredCommand.ListFrom(stored);
            var merged = CommandMerge.Merge(unsent, known, incoming);
            if (submit?.Body is not null && ChangesAnswers(incoming, unsent))
            {
                merged = merged with { Pending = [.. merged.Pending.Where(c => c.Command != Complete)] };
                await store.SetReviewAsync(server, link).ConfigureAwait(false);
                submit = submit with { Body = null };
            }
            await store.SaveAsync(server, link, merged.StoredThrough, merged.Pending, replace: true).ConfigureAwait(false);
            if (submit is not null) await store.SetThroughAsync(server, link, through = merged.StoredThrough).ConfigureAwait(false);
        }
        return submit?.Body is { } complete ? await SubmitAsync(api, link, form, complete, through, cancel).ConfigureAwait(false) : null;
    }

    private const string Complete = "CompleteForm";

    private async Task<string?> SubmitAsync(ApiConnection api, ShareLink link, string form, string body, int through, CancellationToken cancel)
    {
        var server = api.Server.Origin;
        // The commands can have been stored in an earlier run, and others can have gone on since.
        var (listed, later) = await RequestAsync(api, HttpMethod.Get, $"{form}/commands?after={through}", null, cancel).ConfigureAwait(false);
        if (listed == HttpStatusCode.NotFound) return NotFound;
        if (listed != HttpStatusCode.OK) throw new HttpRequestException($"The server answered {(int)listed}.");
        if (ChangesAnswers(StoredCommand.ListFrom(later), await store.UnsentAsync(server, link).ConfigureAwait(false)))
        {
            await store.SetReviewAsync(server, link).ConfigureAwait(false);
            return null;
        }
        var (status, text) = await RequestAsync(api, HttpMethod.Patch, form + "/submit", body, cancel).ConfigureAwait(false);
        return status switch
        {
            _ when (int)status is >= 200 and < 300 => await SentAsync(server, link).ConfigureAwait(false),
            HttpStatusCode.NotFound => NotFound,
            // An earlier submit of this phone can have arrived, and only its answer was lost.
            HttpStatusCode.Conflict => await IsOursAsync(api, form, cancel).ConfigureAwait(false) ? await SentAsync(server, link).ConfigureAwait(false) : AlreadySubmitted,
            HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge => Message(text, status),
            _ => throw new HttpRequestException($"The server answered {(int)status}."),
        };
    }

    private async Task<string?> SentAsync(Uri server, ShareLink link)
    {
        await store.ForgetAsync(server, link).ConfigureAwait(false);
        return null;
    }

    // The log of a submitted form still shows who completed it, by the visitor cookie of this phone.
    private static async Task<bool> IsOursAsync(ApiConnection api, string form, CancellationToken cancel)
    {
        var (status, commands) = await RequestAsync(api, HttpMethod.Get, form + "/commands", null, cancel).ConfigureAwait(false);
        if (status != HttpStatusCode.OK) throw new HttpRequestException($"The server answered {(int)status}.");
        return (JsonNode.Parse(commands) as JsonArray)?.LastOrDefault(c => (string?)c?["command"] == Complete)?["mine"]?.GetValue<bool>() ?? false;
    }

    // Whether others gave the form answers that the person did not see when they completed it.
    private static bool ChangesAnswers(List<StoredCommand> incoming, List<StoredCommand> own)
    {
        var known = own.Select(c => c.Key).ToHashSet();
        var start = own.FirstOrDefault(c => c.Command == "StartForm");
        return incoming.Any(c => !known.Contains(c.Key) && (c.Command is "ChangeAnswer" or "JumpTo"
            || c.Command == "StartForm" && start is not null && !JsonNode.DeepEquals(c.Payload["data"], start.Payload["data"])));
    }

    private static List<StoredCommand> Batch(List<StoredCommand> unsent)
    {
        var chars = 0;
        // At least one, however large.
        return [.. unsent.TakeWhile((c, i) => i < BatchSize && ((chars += c.Payload.ToJsonString().Length) <= BatchChars || i == 0))];
    }

    private static string Message(string body, HttpStatusCode status)
    {
        try
        {
            if (JsonSerializer.Deserialize<Problem>(body, JsonSerializerOptions.Web)?.Message is { } text) return text;
        }
        catch (JsonException)
        {
        }
        return $"The server answered {(int)status}.";
    }

    private static async Task<(HttpStatusCode Status, string Body)> RequestAsync(ApiConnection api, HttpMethod method, string path, string? body, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(SurveyBridge.SendTimeout(body, api.Reach.IsLost));
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await api.Http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
    }
}
