namespace AweMultitool.Tests.Core.Formats.Archives;

/// <summary>Records stored-range reads without changing MemoryStream's internal virtual length behavior.</summary>
internal sealed class InstallShieldReadProbeStream(byte[] data) : Stream
{
    private readonly MemoryStream _inner = new(data, writable: false);
    /// <summary>The greatest requested stored read, including incomplete reads.</summary>
    internal int MaximumRequest { get; private set; }
    /// <summary>The number of stored bytes consumed.</summary>
    internal long BytesRead { get; private set; }
    /// <summary>Whether owning decoder disposal closed this stored source.</summary>
    internal bool Disposed { get; private set; }
    /// <summary>Gets whether the owned memory stream remains readable.</summary>
    public override bool CanRead => _inner.CanRead;
    /// <summary>Gets whether the stored range exposes its independent position.</summary>
    public override bool CanSeek => _inner.CanSeek;
    /// <summary>Gets false because fixture input is read-only.</summary>
    public override bool CanWrite => false;
    /// <summary>Gets the complete stored range length.</summary>
    public override long Length => _inner.Length;
    /// <summary>Gets or sets the stored cursor, independent of decoded position.</summary>
    public override long Position { get => _inner.Position; set => _inner.Position = value; }
    /// <summary>Records a byte-array read through the span implementation.</summary>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    /// <summary>Records both the requested and actually consumed stored bytes.</summary>
    public override int Read(Span<byte> buffer)
    {
        MaximumRequest = Math.Max(MaximumRequest, buffer.Length);
        var read = _inner.Read(buffer);
        BytesRead += read;
        return read;
    }
    /// <summary>Provides equivalent observable reads for the asynchronous decoder route.</summary>
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Read(buffer.Span));
    }
    /// <summary>Closes the owned fixture buffer and records retirement without consuming remaining bytes.</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing) { Disposed = true; _inner.Dispose(); }
        base.Dispose(disposing);
    }
    /// <summary>Performs the memory stream's no-op flush.</summary>
    public override void Flush() => _inner.Flush();
    /// <summary>Delegates seek operations on the stored fixture range.</summary>
    public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
    /// <summary>Rejects source length changes.</summary>
    public override void SetLength(long value) => throw new NotSupportedException();
    /// <summary>Rejects source payload changes.</summary>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
