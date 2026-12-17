using System.Collections.Concurrent;

namespace FormBuilder.FormApi.Messaging;

// Enabled when there is a broker. Without one nobody would publish the rows, so write none.
public sealed class Outbox(bool enabled)
{
    private readonly ConcurrentDictionary<Guid, bool> _tenants = new();
    private readonly SemaphoreSlim _wake = new(0);

    public bool Enabled { get; } = enabled;

    // Call it after the commit. It saves the wait for the dispatcher's next sweep.
    public void Wake(Guid tenant)
    {
        _tenants[tenant] = true;
        if (_wake.CurrentCount == 0) _wake.Release();
    }

    // Take the tenant before reading its rows: a submit after the read then wakes it again.
    public bool TryTake(out Guid tenant)
    {
        foreach (var (id, _) in _tenants)
            if (_tenants.TryRemove(id, out _))
            {
                tenant = id;
                return true;
            }
        tenant = default;
        return false;
    }

    public Task WaitAsync(TimeSpan timeout, CancellationToken ct) => _wake.WaitAsync(timeout, ct);
}
