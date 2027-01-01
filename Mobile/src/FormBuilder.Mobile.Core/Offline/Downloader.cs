using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FormBuilder.Mobile.Core.Api;

namespace FormBuilder.Mobile.Core.Offline;

// Brings the open public forms to this phone: the manifest says what there is, and only what is new
// is loaded. What was saved stays when it is interrupted, and the next run goes on from there.
public sealed class Downloader(Connections connections, ISettings settings, BuildInfo build, OfflineStore store, Action<string>? log = null, TimeProvider? time = null)
{
    private const string Manifest = "/api/public/offline";
    // The server takes at most 100 of each.
    private const int BatchSize = 100;
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(60);

    private readonly Lock _gate = new();
    private Task<bool>? _running;

    // True when this phone has everything. A call during a run joins it. Never throws.
    // `progress`: how many forms and definitions are here, of those that were missing.
    public Task<bool> RunAsync(Action<int, int>? progress = null)
    {
        lock (_gate) return _running is { IsCompleted: false } ? _running : _running = Task.Run(() => TryAsync(progress));
    }

    private async Task<bool> TryAsync(Action<int, int>? progress)
    {
        try
        {
            return await LoadAsync(connections.Saved(settings, build), progress).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            log?.Invoke($"Downloader: {e.Message}");
            // Also when nothing came in time, which no handler can tell from a cancelled request.
            if (Reach.IsLost(e)) connections.Reach.Report(true);
            return false;
        }
    }

    private async Task<bool> LoadAsync(ApiConnection api, Action<int, int>? progress)
    {
        var server = api.Server.Origin;
        using var request = new HttpRequestMessage(HttpMethod.Get, Manifest);
        var last = await store.LastSyncAsync(server).ConfigureAwait(false);
        if (last is { } known) request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Parse(known.Tag));
        using var response = await SendAsync(api, request).ConfigureAwait(false);
        var now = (time ?? TimeProvider.System).GetUtcNow();
        if (response.StatusCode == HttpStatusCode.NotModified && last is not null)
        {
            await store.SetLastSyncAsync(server, last.Value.Tag, now).ConfigureAwait(false);
            return true;
        }
        var manifest = await ReadAsync<OfflineManifest>(response).ConfigureAwait(false);
        if (await store.UseManifestAsync(server, manifest).ConfigureAwait(false) is not { } missing) return false;

        var types = new Queue<TypeRef>(missing.Types);
        var forms = new Queue<FormRef>(missing.Forms);
        var isAll = true;
        var total = types.Count + forms.Count;
        while (types.Count + forms.Count > 0)
        {
            progress?.Invoke(total - types.Count - forms.Count, total);
            var (askedTypes, askedForms) = (Take(types), Take(forms));
            using var ask = new HttpRequestMessage(HttpMethod.Post, Manifest + "/content") { Content = JsonContent.Create(new Missing(askedTypes, askedForms)) };
            using var answer = await SendAsync(api, ask).ConfigureAwait(false);
            var content = await ReadAsync<OfflineContent>(answer).ConfigureAwait(false);
            if (!await store.SaveContentAsync(server, content).ConfigureAwait(false)) return false;
            isAll &= content.UnreadTenants.Count == 0;

            // To the end of the queue, so that long logs do not hold up the other forms.
            var later = content.Later.ToHashSet();
            foreach (var type in askedTypes.Where(t => later.Contains(t.Id))) types.Enqueue(type);
            foreach (var form in askedForms.Where(f => later.Contains(f.Token))) forms.Enqueue(form);
            var parts = content.Forms.Where(f => !f.Complete && f.Commands.Count > 0).ToDictionary(f => f.Token, f => f.Commands[^1].GetProperty("seq").GetInt32());
            foreach (var form in askedForms.Where(f => parts.ContainsKey(f.Token))) forms.Enqueue(form with { After = parts[form.Token] });
            // The server always sends something. Without this a mistake there would never end here.
            if (later.Count > 0 && content.Types.Count + content.Forms.Count == 0) throw new HttpRequestException("The server sent no forms.");
        }
        if (isAll && response.Headers.ETag is { } tag) await store.SetLastSyncAsync(server, tag.ToString(), now).ConfigureAwait(false);
        return isAll;
    }

    private static List<T> Take<T>(Queue<T> queue)
    {
        var taken = new List<T>();
        while (taken.Count < BatchSize && queue.TryDequeue(out var next)) taken.Add(next);
        return taken;
    }

    private static async Task<HttpResponseMessage> SendAsync(ApiConnection api, HttpRequestMessage request)
    {
        // With the body: one answer holds a few MB, or one large photo.
        using var timeout = new CancellationTokenSource(CallTimeout);
        return await api.Http.SendAsync(request, timeout.Token).ConfigureAwait(false);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(JsonSerializerOptions.Web).ConfigureAwait(false) ?? throw new JsonException("Empty answer.");
    }
}
