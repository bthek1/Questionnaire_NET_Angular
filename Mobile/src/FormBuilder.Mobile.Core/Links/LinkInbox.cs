namespace FormBuilder.Mobile.Core.Links;

// Links the phone hands to the app. One can arrive before the first screen exists (a cold start
// from a link), so it waits until the app says it is ready; only the newest one is kept.
public sealed class LinkInbox(Func<string, Task> open)
{
    private readonly Lock _gate = new();
    private string? _pending;
    private bool _ready;

    public Task ReceiveAsync(string? link)
    {
        if (string.IsNullOrWhiteSpace(link)) return Task.CompletedTask;
        lock (_gate)
        {
            if (!_ready)
            {
                _pending = link;
                return Task.CompletedTask;
            }
        }
        return open(link);
    }

    public Task ReadyAsync()
    {
        string? pending;
        lock (_gate)
        {
            if (_ready) return Task.CompletedTask;
            _ready = true;
            (pending, _pending) = (_pending, null);
        }
        return pending is null ? Task.CompletedTask : open(pending);
    }
}
