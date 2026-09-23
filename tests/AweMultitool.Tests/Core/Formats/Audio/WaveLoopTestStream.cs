namespace AweMultitool.Tests.Core.Formats.Audio;

/// <summary>Tracks bounded loop I/O and injects short reads, early EOF, cancellation or write failure.</summary>
internal sealed class WaveLoopTestStream : Stream
{
    private readonly MemoryStream _storage = new();

    /// <summary>Copies the small fixture and leaves its incoming position at zero.</summary>
    /// <param name="bytes">Initial source or destination bytes; omitted for an empty destination.</param>
    internal WaveLoopTestStream(byte[]? bytes = null)
    {
        if (bytes is not null) _storage.Write(bytes);
        _storage.Position = 0;
    }

    /// <summary>Restricts actual read progress while retaining the original requested-buffer observation.</summary>
    internal int MaximumReadSize { get; init; } = 997;
    /// <summary>Simulates an early EOF despite the originally reported stream length.</summary>
    internal long EndAfterBytes { get; init; } = long.MaxValue;
    /// <summary>Injects an output failure after this much successful progress.</summary>
    internal long FailWritesAfterBytes { get; init; } = long.MaxValue;
    /// <summary>Runs after successful read progress, allowing cancellation inside an in-flight operation.</summary>
    internal Action? AfterRead { get; set; }
    /// <summary>Runs after successful write progress, including the final write.</summary>
    internal Action? AfterWrite { get; set; }
    /// <summary>Whether the destination allows seeking; false verifies strictly sequential output.</summary>
    internal bool AllowSeeking { get; init; } = true;
    /// <summary>Total sample bytes copied from the borrowed source.</summary>
    internal long BytesRead { get; private set; }
    /// <summary>Total bytes appended by the streamed renderer.</summary>
    internal long BytesWritten { get; private set; }
    /// <summary>Largest source buffer requested, independent of short-read progress.</summary>
    internal int LargestRead { get; private set; }
    /// <summary>Largest output write, including the small header and pad.</summary>
    internal int LargestWrite { get; private set; }
    /// <summary>Whether the caller or renderer has closed the fixture.</summary>
    internal bool IsDisposed { get; private set; }
    /// <summary>The borrowed source remains readable until its owner closes it.</summary>
    public override bool CanRead => _storage.CanRead;
    /// <summary>The borrowed destination remains writable until its owner closes it.</summary>
    public override bool CanWrite => _storage.CanWrite;
    /// <summary>Returns the deliberately restricted seek capability.</summary>
    public override bool CanSeek => AllowSeeking && _storage.CanSeek;
    /// <summary>Rejects attempts to query length on a sequential destination.</summary>
    public override long Length => AllowSeeking ? _storage.Length : throw new NotSupportedException();
    /// <summary>Rejects either positional access on a sequential destination.</summary>
    public override long Position
    {
        get => AllowSeeking ? _storage.Position : throw new NotSupportedException();
        set
        {
            if (!AllowSeeking) throw new NotSupportedException();
            _storage.Position = value;
        }
    }

    /// <summary>Returns a bounded short read or injected early EOF without running any background task.</summary>
    /// <param name="buffer">The requested destination span.</param>
    /// <param name="cancellationToken">The renderer's exact cancellation token.</param>
    /// <returns>The actual copied byte count.</returns>
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Read(buffer.Span));
    }

    /// <summary>Applies the same read limits and fault injection to synchronous span reads.</summary>
    /// <param name="buffer">The requested sample buffer.</param>
    /// <returns>The actual short-read count.</returns>
    public override int Read(Span<byte> buffer)
    {
        LargestRead = Math.Max(LargestRead, buffer.Length);
        if (buffer.Length > 64 * 1024) throw new InvalidOperationException("An unbounded sample read was requested.");
        var count = (int)Math.Min(Math.Min(buffer.Length, MaximumReadSize), Math.Max(0, EndAfterBytes - BytesRead));
        var read = _storage.Read(buffer[..count]);
        BytesRead += read;
        if (read > 0) AfterRead?.Invoke();
        return read;
    }

    /// <summary>Routes array reads through the same bounded observation.</summary>
    /// <param name="buffer">The caller's sample buffer.</param>
    /// <param name="offset">The first writable array element.</param>
    /// <param name="count">The requested byte count.</param>
    /// <returns>The actual copied byte count.</returns>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <summary>Records exact sequential output or injects a failure before the next write changes the destination.</summary>
    /// <param name="buffer">The next header, audio or pad bytes.</param>
    /// <param name="cancellationToken">The renderer's exact cancellation token.</param>
    /// <returns>Synchronous completion after writing the requested bytes.</returns>
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    /// <summary>Writes to private storage without letting its capacity management observe the borrowed stream's seek restrictions.</summary>
    /// <param name="buffer">The next sequential output bytes.</param>
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        LargestWrite = Math.Max(LargestWrite, buffer.Length);
        if (buffer.Length > 64 * 1024) throw new InvalidOperationException("An unbounded output write was requested.");
        if (BytesWritten >= FailWritesAfterBytes) throw new IOException("Injected output failure.");
        _storage.Write(buffer);
        BytesWritten += buffer.Length;
        AfterWrite?.Invoke();
    }

    /// <summary>Routes array writes through the same bounded observation.</summary>
    /// <param name="buffer">The caller's bytes.</param>
    /// <param name="offset">The first readable element.</param>
    /// <param name="count">The requested byte count.</param>
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    /// <summary>Copies output for assertions without granting the renderer random access.</summary>
    /// <returns>The exact prepared bytes.</returns>
    internal byte[] ToArray() => _storage.ToArray();

    /// <summary>Flushes fixture-owned storage without changing its position.</summary>
    public override void Flush() => _storage.Flush();

    /// <summary>Allows seeking only when the borrowed source explicitly advertises that capability.</summary>
    /// <param name="offset">The displacement.</param>
    /// <param name="origin">The displacement origin.</param>
    /// <returns>The resulting position.</returns>
    public override long Seek(long offset, SeekOrigin origin)
        => AllowSeeking ? _storage.Seek(offset, origin) : throw new NotSupportedException();

    /// <summary>Rejects truncation or resizing through the borrowed stream.</summary>
    /// <param name="value">The unsupported requested size.</param>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <summary>Marks disposal so tests can distinguish renderer ownership from their own cleanup.</summary>
    /// <param name="disposing">Whether managed stream disposal was requested.</param>
    protected override void Dispose(bool disposing)
    {
        IsDisposed = true;
        if (disposing) _storage.Dispose();
        base.Dispose(disposing);
    }
}
