using System.Net;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace FormBuilder.Mobile.Core.Live;

// What the stream says: the newest stored seq of an open form, never answers.
public sealed record FormSignal(int? Seq, bool Submitted);

// Reads `.../commands/stream` (Server-Sent Events). The first signal comes at once with the newest
// seq, so a reconnect misses nothing. Pings keep the connection open and are skipped here.
public static class FormSignals
{
    public const string Changed = "changed";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string StreamPath(Guid tenant, Guid token) =>
        $"/api/tenants/{tenant}/forms/by-token/{token}/commands/stream";

    // The first signal, or null when the stream ends without one. Reads and closes the stream on a
    // pool thread: Android refuses network calls on the main thread, closing included.
    public static Task<FormSignal?> FirstAsync(HttpClient http, string path, CancellationToken cancel = default) =>
        Task.Run(async () =>
        {
            await foreach (var signal in ReadAsync(http, path, cancel).ConfigureAwait(false)) return signal;
            return (FormSignal?)null;
        }, cancel);

    // Ends when the form is submitted (204, or a signal that says so). Throws for an error answer.
    public static async IAsyncEnumerable<FormSignal> ReadAsync(HttpClient http, string path,
        [EnumeratorCancellation] CancellationToken cancel = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Accept.ParseAdd("text/event-stream");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NoContent) yield break;
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        await foreach (var item in SseParser.Create(new EagerStream(body)).EnumerateAsync(cancel).ConfigureAwait(false))
        {
            if (item.EventType != Changed) continue;
            var signal = JsonSerializer.Deserialize<FormSignal>(item.Data, Json)!;
            yield return signal;
            if (signal.Submitted) yield break;
        }
    }
}
