namespace AweMultitool.Tests.Core.Formats.Images;

/// <summary>Provides short reads, observable consumption, and deliberately stale lengths for DDS cursor tests.</summary>
internal sealed class DdsReadProbeStream : Stream
{
    private readonly MemoryStream _inner;
    private readonly int _maximumRead;
    private readonly long? _declaredLength;
    private readonly bool _seekable;
    private readonly CancellationTokenSource? _cancellation;
    private readonly long _cancelAtPosition;

    /// <summary>Wraps owned fixture bytes without allowing writes or allocating a claimed large payload.</summary>
    /// <param name="payload">The physically available bytes, borrowed until the stream is disposed.</param>
    /// <param name="maximumRead">The largest individual read returned to the parser.</param>
    /// <param name="declaredLength">An optional advertised length exceeding the real payload.</param>
    /// <param name="seekable">Whether the stream advertises seek support.</param>
    /// <param name="cancellation">An optional source canceled after a read reaches the configured position.</param>
    /// <param name="cancelAtPosition">The absolute read position that triggers cancellation.</param>
    internal DdsReadProbeStream(byte[] payload, int maximumRead = 7, long? declaredLength = null,
        bool seekable = true, CancellationTokenSource? cancellation = null,
        long cancelAtPosition = long.MaxValue)
    {
        _inner = new MemoryStream(payload, writable: false);
        _maximumRead = maximumRead;
        _declaredLength = declaredLength;
        _seekable = seekable;
        _cancellation = cancellation;
        _cancelAtPosition = cancelAtPosition;
    }

    /// <summary>Gets the number of physical bytes consumed by all reads.</summary>
    internal long BytesRead { get; private set; }

    /// <summary>Gets the largest buffer requested by the parser, before short-read limiting.</summary>
    internal int LargestReadRequest { get; private set; }

    /// <summary>Gets whether the fixture permits seeking.</summary>
    public override bool CanSeek => _seekable && _inner.CanSeek;

    /// <summary>Gets whether the borrowed bytes remain readable.</summary>
    public override bool CanRead => _inner.CanRead;

    /// <summary>Gets whether writes are supported; fixture bytes remain read-only.</summary>
    public override bool CanWrite => false;

    /// <summary>Gets the advertised length, independently of the physically available bytes.</summary>
    public override long Length => _declaredLength ?? _inner.Length;

    /// <summary>Gets or changes the absolute physical cursor for embedded-surface tests.</summary>
    public override long Position
    {
        get => _inner.Position;
        set => _inner.Position = value;
    }

    /// <summary>Returns a bounded fragment and records cancellation after the returned bytes have been consumed.</summary>
    /// <param name="buffer">The destination requested by the parser.</param>
    /// <returns>The physical bytes copied, or zero at the real end of the payload.</returns>
    public override int Read(Span<byte> buffer)
    {
        LargestReadRequest = Math.Max(LargestReadRequest, buffer.Length);
        var count = _inner.Read(buffer[..Math.Min(buffer.Length, _maximumRead)]);
        BytesRead += count;
        if (Position >= _cancelAtPosition) _cancellation?.Cancel();
        return count;
    }

    /// <summary>Routes array reads through the same bounded and observable read implementation.</summary>
    /// <param name="buffer">The destination array.</param>
    /// <param name="offset">The destination's first byte.</param>
    /// <param name="count">The requested number of bytes.</param>
    /// <returns>The physically available fragment copied into the destination.</returns>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <summary>Preserves normal memory-stream seeking, except when the fixture explicitly disables it.</summary>
    /// <param name="offset">The displacement relative to the requested origin.</param>
    /// <param name="origin">The reference position used for seeking.</param>
    /// <returns>The resulting absolute cursor position.</returns>
    /// <exception cref="NotSupportedException">The fixture advertises a nonseekable source.</exception>
    public override long Seek(long offset, SeekOrigin origin) =>
        _seekable ? _inner.Seek(offset, origin) : throw new NotSupportedException("The fixture is not seekable.");

    /// <summary>Flushes the underlying memory cursor, which has no pending writes.</summary>
    public override void Flush() => _inner.Flush();

    /// <summary>Rejects changes to the physical fixture length.</summary>
    /// <param name="value">The unsupported new length.</param>
    /// <exception cref="NotSupportedException">The fixture is read-only.</exception>
    public override void SetLength(long value) => throw new NotSupportedException("The fixture is read-only.");

    /// <summary>Rejects writes to the fixture.</summary>
    /// <param name="buffer">The unsupported input buffer.</param>
    /// <param name="offset">The unsupported input offset.</param>
    /// <param name="count">The unsupported input length.</param>
    /// <exception cref="NotSupportedException">The fixture is read-only.</exception>
    public override void Write(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException("The fixture is read-only.");

    /// <summary>Disposes the cursor owned by this test helper without changing the fixture array.</summary>
    /// <param name="disposing">Whether managed cursor resources should be released.</param>
    protected override void Dispose(bool disposing)
    {
        if (disposing) _inner.Dispose();
        base.Dispose(disposing);
    }
}
