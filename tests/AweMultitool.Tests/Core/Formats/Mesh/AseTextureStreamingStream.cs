// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Generates trailing bytes on demand and measures actual read requests without a large fixture buffer.</summary>
internal sealed class AseTextureStreamingStream(byte[] prefix, long length, bool seekable, Action<long> onRead) : Stream
{
    private long _position;
    /// <summary>Whether the adapter retired this acquired stream.</summary>
    internal bool Disposed { get; private set; }
    /// <summary>Total bytes delivered, including any repeated reads of a seekable input.</summary>
    internal long BytesRead { get; private set; }
    /// <summary>The largest requested source read, independent of the returned byte count.</summary>
    internal int MaximumReadRequest { get; private set; }
    /// <inheritdoc />
    public override bool CanRead => !Disposed;
    /// <inheritdoc />
    public override bool CanSeek => seekable && !Disposed;
    /// <inheritdoc />
    public override bool CanWrite => false;
    /// <inheritdoc />
    public override long Length => seekable ? length : throw new NotSupportedException();
    /// <inheritdoc />
    public override long Position
    {
        get => seekable ? _position : throw new NotSupportedException();
        set => Seek(value, SeekOrigin.Begin);
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    /// <inheritdoc />
    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        MaximumReadRequest = Math.Max(MaximumReadRequest, buffer.Length);
        var count = (int)Math.Min(buffer.Length, Math.Max(0, length - _position));
        var output = buffer[..count];
        output.Fill(0xA5);
        if (_position < prefix.Length)
            prefix.AsSpan((int)_position, Math.Min(count, prefix.Length - (int)_position)).CopyTo(output);
        _position += count;
        BytesRead += count;
        if (count != 0) onRead(BytesRead);
        return count;
    }

    /// <inheritdoc />
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Read(buffer.Span));
    }

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        if (!seekable) throw new NotSupportedException();
        var position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => checked(_position + offset),
            SeekOrigin.End => checked(length + offset),
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        };
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        return _position = position;
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing) Disposed = true;
        base.Dispose(disposing);
    }
    /// <inheritdoc />
    public override void Flush() => throw new NotSupportedException();
    /// <inheritdoc />
    public override void SetLength(long value) => throw new NotSupportedException();
    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
