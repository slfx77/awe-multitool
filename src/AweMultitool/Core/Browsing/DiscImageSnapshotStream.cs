namespace AweMultitool.Core.Browsing;

/// <summary>Checks selected-image snapshot stamps around bounded reads while borrowing a shared disc entry stream.</summary>
/// <remarks>The caller retains the image's browser lease. This wrapper owns only its entry cursor and delegates
/// retained and per-call cancellation to Shared. Reads, seeks and disposal on one cursor must not overlap.</remarks>
internal sealed class DiscImageSnapshotStream(Stream inner, Action verify) : Stream
{
    private const int MaximumReadBytes = 64 * 1024;

    /// <summary>Reflects the independently owned cursor's readable lifetime.</summary>
    public override bool CanRead => inner.CanRead;
    /// <summary>Preserves Shared's seekable exact entry range for the contents reader.</summary>
    public override bool CanSeek => inner.CanSeek;
    /// <summary>Rejects mutation of the original image.</summary>
    public override bool CanWrite => false;
    /// <summary>The original payload length, excluding sector padding.</summary>
    public override long Length => inner.Length;
    /// <summary>The independent payload-relative cursor, checked against the retained source when changed.</summary>
    public override long Position
    {
        get => inner.Position;
        set { verify(); inner.Position = value; }
    }

    /// <summary>Reads a validated array segment through the same bounded snapshot checks.</summary>
    public override int Read(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        return Read(buffer.AsSpan(offset, count));
    }

    /// <summary>Checks the selected CUE and image before and after each bounded payload read, including EOF.</summary>
    public override int Read(Span<byte> buffer)
    {
        verify();
        var read = inner.Read(buffer[..Math.Min(buffer.Length, MaximumReadBytes)]);
        verify();
        return read;
    }

    /// <summary>Reads one byte without allocating a payload buffer.</summary>
    public override int ReadByte()
    {
        Span<byte> value = stackalloc byte[1];
        return Read(value) == 0 ? -1 : value[0];
    }

    /// <summary>Preserves asynchronous array reads and per-call cancellation.</summary>
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    /// <summary>Delegates cancellation and sector reading to Shared, with bounded input and stamp validation.</summary>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        verify();
        var read = await inner.ReadAsync(buffer[..Math.Min(buffer.Length, MaximumReadBytes)], cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        verify();
        return read;
    }

    /// <summary>Preserves exact-range seek behavior after checking the original input stamps.</summary>
    public override long Seek(long offset, SeekOrigin origin) { verify(); return inner.Seek(offset, origin); }
    /// <summary>Delegates the read-only cursor's no-op flush and disposal check.</summary>
    public override void Flush() => inner.Flush();
    /// <summary>Rejects changing the declared payload range.</summary>
    public override void SetLength(long value) => throw new NotSupportedException("Disc payload streams are read-only.");
    /// <summary>Rejects modification of the original image.</summary>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("Disc payload streams are read-only.");

    /// <summary>Releases only the entry cursor, leaving image ownership with the retained browser source.</summary>
    protected override void Dispose(bool disposing)
    {
        try { if (disposing) inner.Dispose(); }
        finally { base.Dispose(disposing); }
    }
}
