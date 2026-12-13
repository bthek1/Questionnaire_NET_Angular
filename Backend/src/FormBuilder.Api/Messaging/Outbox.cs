namespace FormBuilder.Api.Messaging;

// Enabled when there is a broker. Without one nobody would publish the rows, so write none.
public sealed class Outbox(bool enabled)
{
    private readonly SemaphoreSlim _wake = new(0);

    public bool Enabled { get; } = enabled;

    // Call it after the commit. It saves the wait for the dispatcher's next look.
    public void Wake()
    {
        if (_wake.CurrentCount == 0) _wake.Release();
    }

    public Task WaitAsync(TimeSpan timeout, CancellationToken ct) => _wake.WaitAsync(timeout, ct);
}
