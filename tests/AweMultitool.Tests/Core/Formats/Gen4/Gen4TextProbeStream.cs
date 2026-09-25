namespace AweMultitool.Tests.Core.Formats.Gen4;

/// <summary>A borrowed nonseekable text input that exposes short-read, failure and cancellation behavior.</summary>
internal sealed class Gen4TextProbeStream : MemoryStream
{
    private readonly int _chunkSize;
    private readonly Action<int>? _afterRead;

    /// <summary>Starts after an unrelated prefix and limits each synchronous read without exposing seek metadata.</summary>
    /// <param name="bytes">The original text payload.</param>
    /// <param name="chunkSize">The largest returned chunk.</param>
    /// <param name="afterRead">Optional callback after each successful read.</param>
    internal Gen4TextProbeStream(byte[] bytes, int chunkSize = 3, Action<int>? afterRead = null)
        : base(new byte[] { 0x3d, 0x58, 0x0a }.Concat(bytes).ToArray(), writable: false)
    {
        base.Position = 3;
        _chunkSize = chunkSize;
        _afterRead = afterRead;
    }

    /// <summary>Whether a reader attempted to dispose its borrowed input.</summary>
    internal bool WasDisposed { get; private set; }
    /// <summary>The number of synchronous read requests made by the reader.</summary>
    internal int ReadCalls { get; private set; }
    /// <summary>An optional read-call ordinal that throws an input failure.</summary>
    internal int? FailReadCall { get; init; }
    /// <inheritdoc />
    public override bool CanSeek => false;
    /// <inheritdoc />
    public override long Length => throw new NotSupportedException();
    /// <inheritdoc />
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    /// <summary>Returns a short read or the configured failure while recording access.</summary>
    /// <param name="buffer">The caller's destination buffer.</param>
    /// <param name="offset">The destination start.</param>
    /// <param name="count">The requested byte count.</param>
    /// <returns>The number of bytes copied.</returns>
    public override int Read(byte[] buffer, int offset, int count)
    {
        ReadCalls++;
        if (FailReadCall == ReadCalls) throw new IOException("Synthetic text read failure.");
        var read = base.Read(buffer, offset, Math.Min(count, _chunkSize));
        _afterRead?.Invoke(ReadCalls);
        return read;
    }

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();

    /// <summary>Records disposal without changing the base stream's normal release behavior.</summary>
    /// <param name="disposing">Whether managed disposal was requested.</param>
    protected override void Dispose(bool disposing)
    {
        WasDisposed = true;
        base.Dispose(disposing);
    }
}
