using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Browsing;

/// <summary>Owns an independent file handle and a seekable exact OMT payload range with bounded cancellable reads.</summary>
/// <remarks>Read, seek and disposal on one stream must not overlap. Other streams own independent cursors and handles.
/// Source retirement never closes an admitted stream. Each read checks the original filesystem stamp before and after I/O.</remarks>
internal sealed class OmtEntryStream : Stream
{
    private const int MaximumReadBytes = 64 * 1024;
    private readonly FileStream _owner;
    private readonly ReadOnlyFileRangeStream _range;
    private readonly OmtSourceStamp _stamp;
    private readonly CancellationToken _sourceCancellation;
    private bool _disposed;

    /// <summary>Validates the range before accepting ownership of the supplied file handle.</summary>
    /// <param name="owner">Independent readable file retained through stream retirement.</param>
    /// <param name="stamp">Original container evidence, independent of the source object's lifetime.</param>
    /// <param name="offset">Original payload offset.</param>
    /// <param name="length">Exact original payload length.</param>
    /// <param name="cancellationToken">Cancellation retained for every operation on this stream.</param>
    /// <exception cref="ArgumentException">The handle or declared range is invalid.</exception>
    internal OmtEntryStream(FileStream owner, OmtSourceStamp stamp, long offset, long length,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(stamp);
        cancellationToken.ThrowIfCancellationRequested();
        stamp.Verify();
        if (owner.Length != stamp.Length) throw new IOException("The opened OMT file has a different length from its source snapshot.");
        _range = new ReadOnlyFileRangeStream(owner.SafeFileHandle, offset, length);
        _owner = owner; _stamp = stamp; _sourceCancellation = cancellationToken;
    }

    /// <summary>Whether this independently owned range is still readable.</summary>
    public override bool CanRead => !_disposed;
    /// <summary>Whether the exact payload cursor can still seek within its original range.</summary>
    public override bool CanSeek => !_disposed;
    /// <summary>False because source payloads are never modified.</summary>
    public override bool CanWrite => false;
    /// <summary>The exact original payload byte count.</summary>
    public override long Length { get { ThrowIfDisposed(); return _range.Length; } }
    /// <summary>The cursor relative to the original payload; setting it cannot access neighboring bytes.</summary>
    public override long Position
    {
        get { ThrowIfDisposed(); return _range.Position; }
        set { CheckRead(); _range.Position = value; }
    }

    /// <summary>Reads a validated destination segment without whole-payload buffering.</summary>
    public override int Read(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        return Read(buffer.AsSpan(offset, count));
    }

    /// <summary>Reads at most 64 KiB after validating cancellation and the source stamp, then validates them again before returning.</summary>
    public override int Read(Span<byte> buffer)
    {
        CheckRead();
        var read = _range.Read(buffer[..Math.Min(buffer.Length, MaximumReadBytes)]);
        CheckRead();
        return read;
    }

    /// <summary>Reads one byte through the same bounded identity and cancellation checks.</summary>
    public override int ReadByte()
    {
        Span<byte> value = stackalloc byte[1];
        return Read(value) == 0 ? -1 : value[0];
    }

    /// <summary>Reads a validated array segment through the asynchronous exact-range implementation.</summary>
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    /// <summary>Combines stream-lifetime and call cancellation while keeping native I/O requests bounded to 64 KiB.</summary>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CheckRead();
        using var linked = _sourceCancellation.CanBeCanceled && cancellationToken.CanBeCanceled &&
            _sourceCancellation != cancellationToken
            ? CancellationTokenSource.CreateLinkedTokenSource(_sourceCancellation, cancellationToken) : null;
        var effective = linked?.Token ?? (_sourceCancellation.CanBeCanceled ? _sourceCancellation : cancellationToken);
        var read = await _range.ReadAsync(buffer[..Math.Min(buffer.Length, MaximumReadBytes)], effective).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        CheckRead();
        return read;
    }

    /// <summary>Moves only this independent cursor within the declared payload range.</summary>
    public override long Seek(long offset, SeekOrigin origin)
    {
        CheckRead();
        return _range.Seek(offset, origin);
    }

    /// <summary>Performs no write because the stream has no output buffer.</summary>
    public override void Flush() => ThrowIfDisposed();
    /// <summary>Rejects mutation of the original container.</summary>
    public override void SetLength(long value) => throw new NotSupportedException("OMT payload streams are read-only.");
    /// <summary>Rejects mutation of the original container.</summary>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("OMT payload streams are read-only.");

    /// <summary>Releases the range and its independent file handle exactly once, without draining unread payload bytes.</summary>
    protected override void Dispose(bool disposing)
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (disposing)
            {
                try { _range.Dispose(); }
                finally { _owner.Dispose(); }
            }
        }
        finally { base.Dispose(disposing); }
    }

    /// <summary>Asynchronously releases the independently owned range and file without requiring the original source object.</summary>
    public override async ValueTask DisposeAsync()
    {
        try
        {
            if (!_disposed)
            {
                _disposed = true;
                try { await _range.DisposeAsync().ConfigureAwait(false); }
                finally { await _owner.DisposeAsync().ConfigureAwait(false); }
            }
        }
        finally
        {
            await base.DisposeAsync().ConfigureAwait(false);
            GC.SuppressFinalize(this);
        }
    }

    /// <summary>Rejects reads after cancellation, retirement or an ordinary container change.</summary>
    private void CheckRead()
    {
        ThrowIfDisposed();
        _sourceCancellation.ThrowIfCancellationRequested();
        _stamp.Verify();
    }

    /// <summary>Checks this cursor's lifetime without consulting or retaining its original source owner.</summary>
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
