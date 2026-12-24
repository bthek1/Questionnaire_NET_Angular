namespace FormBuilder.Mobile.Core.Live;

// Hands over what has arrived at once. Android's HTTP handler wraps an answer in a BufferedStream,
// whose ReadAsync gives its last buffered bytes only together with the next ones from the network. A
// read at least as large as its buffer passes it by, so this one always asks for that much, and keeps
// what the reader has no room for.
internal sealed class EagerStream(Stream inner) : Stream
{
    // More than the handler's buffer (4 KB by default).
    private readonly byte[] _buffer = new byte[16 * 1024];
    private Memory<byte> _rest;

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
    {
        if (_rest.IsEmpty) _rest = _buffer.AsMemory(0, await inner.ReadAsync(_buffer.AsMemory(), cancel).ConfigureAwait(false));
        var count = Math.Min(buffer.Length, _rest.Length);
        _rest[..count].CopyTo(buffer);
        _rest = _rest[count..];
        return count;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancel) =>
        ReadAsync(buffer.AsMemory(offset, count), cancel).AsTask();

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
