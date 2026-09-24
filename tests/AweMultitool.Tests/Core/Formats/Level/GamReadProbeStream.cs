namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>Exposes a borrowed nonseekable byte window with observable short reads and optional cancellation.</summary>
internal sealed class GamReadProbeStream : Stream
{
    private readonly byte[] _bytes;
    private readonly int _maximumRead;
    private readonly CancellationTokenSource? _cancellation;
    private readonly int _cancelAfterBytes;
    private int _cursor;
    private bool _disposed;

    /// <summary>Retains the fixture bytes without copying and starts at the supplied physical origin.</summary>
    /// <param name="bytes">The complete fixture, including any unrelated prefix and suffix.</param>
    /// <param name="origin">The first readable byte of the borrowed window.</param>
    /// <param name="maximumRead">The maximum fragment returned by an individual read.</param>
    /// <param name="cancellation">The optional source canceled after a read reaches the threshold.</param>
    /// <param name="cancelAfterBytes">The consumed-byte threshold for mid-read cancellation.</param>
    internal GamReadProbeStream(byte[] bytes, int origin = 0, int maximumRead = int.MaxValue,
        CancellationTokenSource? cancellation = null, int cancelAfterBytes = int.MaxValue)
    {
        _bytes = bytes;
        _cursor = origin;
        _maximumRead = maximumRead;
        _cancellation = cancellation;
        _cancelAfterBytes = cancelAfterBytes;
    }

    /// <summary>The total bytes physically supplied since construction.</summary>
    internal int BytesRead { get; private set; }

    /// <summary>The largest requested buffer, measured before short-read fragmentation.</summary>
    internal int LargestReadRequest { get; private set; }

    /// <summary>Whether the parser has retired the caller-owned stream.</summary>
    internal bool IsDisposed => _disposed;

    /// <inheritdoc />
    public override bool CanRead => !_disposed;
    /// <inheritdoc />
    public override bool CanSeek => false;
    /// <inheritdoc />
    public override bool CanWrite => false;
    /// <inheritdoc />
    public override long Length => throw new NotSupportedException();
    /// <inheritdoc />
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    /// <summary>Fills only the requested short fragment and signals cancellation after providing its bytes.</summary>
    /// <param name="buffer">The caller-owned destination.</param>
    /// <returns>The bytes supplied, or zero at the physical fixture end.</returns>
    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        LargestReadRequest = Math.Max(LargestReadRequest, buffer.Length);
        var count = Math.Min(Math.Min(buffer.Length, _maximumRead), _bytes.Length - _cursor);
        _bytes.AsSpan(_cursor, count).CopyTo(buffer);
        _cursor += count;
        BytesRead += count;
        if (BytesRead >= _cancelAfterBytes) _cancellation?.Cancel();
        return count;
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    /// <inheritdoc />
    public override void Flush() { }
    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    /// <inheritdoc />
    public override void SetLength(long value) => throw new NotSupportedException();
    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <summary>Records explicit retirement without affecting the independently owned fixture byte array.</summary>
    /// <param name="disposing">Whether retirement was requested by managed disposal.</param>
    protected override void Dispose(bool disposing)
    {
        _disposed = true;
        base.Dispose(disposing);
    }
}
