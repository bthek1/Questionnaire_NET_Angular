using System.Threading.Channels;

namespace FormBuilder.FormApi.Live;

// The open live streams of this API instance, per form.
// Settings (configuration keys):
//   Live:StreamsPerForm     open streams per form before the API answers 503. Default 100.
//   Live:HeartbeatSeconds   silence before a ping, so proxies keep the stream open. Default 15.
public sealed class FormStreams(IConfiguration config) : IFormSignals
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, List<Subscription>> _open = [];
    private readonly int _perForm = config.GetValue("Live:StreamsPerForm", 100);

    public TimeSpan Heartbeat { get; } = TimeSpan.FromSeconds(config.GetValue("Live:HeartbeatSeconds", 15.0));

    public int Count(Guid formId)
    {
        lock (_gate) return _open.GetValueOrDefault(formId)?.Count ?? 0;
    }

    // Null when the form has too many streams. Dispose the subscription to end it.
    public Subscription? Subscribe(Guid tenantId, Guid formId)
    {
        lock (_gate)
        {
            if (!_open.TryGetValue(formId, out var streams)) _open[formId] = streams = [];
            if (streams.Count >= _perForm) return null;
            var subscription = new Subscription(this, tenantId, formId);
            streams.Add(subscription);
            return subscription;
        }
    }

    public void Publish(FormSignal signal)
    {
        lock (_gate)
            foreach (var stream in _open.GetValueOrDefault(signal.FormId) ?? []) stream.Push(signal);
    }

    // For every open form: "look for news", because this instance may have missed signals.
    public void PublishToAll()
    {
        lock (_gate)
            foreach (var stream in _open.Values.SelectMany(x => x)) stream.Push(new FormSignal(stream.TenantId, stream.FormId, null));
    }

    private void Remove(Subscription subscription)
    {
        lock (_gate)
            if (_open.TryGetValue(subscription.FormId, out var streams) && streams.Remove(subscription) && streams.Count == 0)
                _open.Remove(subscription.FormId);
    }

    // Holds one merged signal, not a queue: a slow browser needs only the latest state.
    public sealed class Subscription(FormStreams owner, Guid tenantId, Guid formId) : IDisposable
    {
        private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        private FormSignal? _pending;

        public Guid TenantId { get; } = tenantId;
        public Guid FormId { get; } = formId;

        internal void Push(FormSignal signal)
        {
            lock (_wake)
                _pending = _pending is not { } p ? signal : signal with
                {
                    // An unknown seq wins: it makes the browser load whatever is new.
                    Seq = p.Seq is null || signal.Seq is null ? null : Math.Max(p.Seq.Value, signal.Seq.Value),
                    Submitted = p.Submitted || signal.Submitted,
                };
            _wake.Writer.TryWrite(true);
        }

        // The next signal, or null after `silence` or when the stream ends.
        public async Task<FormSignal?> NextAsync(TimeSpan silence, CancellationToken ct)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(silence);
            try
            {
                while (true)
                {
                    await _wake.Reader.ReadAsync(timeout.Token);
                    lock (_wake)
                        if (_pending is { } signal)
                        {
                            _pending = null;
                            return signal;
                        }
                }
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }

        public void Dispose() => owner.Remove(this);
    }
}
