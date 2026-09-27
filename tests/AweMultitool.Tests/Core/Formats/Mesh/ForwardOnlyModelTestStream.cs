// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Provides a counted sequential input whose position and length are unavailable to its borrower.</summary>
internal sealed class ForwardOnlyModelTestStream(byte[] bytes, Action? beforeFirstRead = null) : Stream
{
    private readonly MemoryStream _input = new(bytes, writable: false);
    private bool _started;
    /// <summary>Whether the borrower incorrectly retired the caller-owned input.</summary>
    internal bool Disposed { get; private set; }
    /// <summary>The original bytes consumed, including incomplete admission attempts.</summary>
    internal long BytesRead { get; private set; }
    /// <summary>Remains readable until its actual owner retires it.</summary>
    public override bool CanRead => !Disposed;
    /// <summary>Random access is unavailable.</summary>
    public override bool CanSeek => false;
    /// <summary>Fixture data is immutable.</summary>
    public override bool CanWrite => false;
    /// <summary>The caller must use source metadata for the original extent.</summary>
    public override long Length => throw new NotSupportedException();
    /// <summary>Neither observing nor setting the cursor is supported.</summary>
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    /// <summary>Consumes the requested range and optionally triggers cancellation at the first payload read.</summary>
    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        if (!_started) { _started = true; beforeFirstRead?.Invoke(); }
        var count = _input.Read(buffer);
        BytesRead += count;
        return count;
    }

    /// <summary>Uses the same counted read for array-based callers.</summary>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <summary>Observes the staging token while retaining the synchronous fixture's read accounting.</summary>
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Read(buffer.Span));
    }

    /// <summary>Records disposal independently of reaching end of input.</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing) { Disposed = true; _input.Dispose(); }
        base.Dispose(disposing);
    }

    /// <summary>No writable state needs flushing.</summary>
    public override void Flush() { }
    /// <summary>Rejects attempts to rewind or seek.</summary>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    /// <summary>Rejects source-size changes.</summary>
    public override void SetLength(long value) => throw new NotSupportedException();
    /// <summary>Rejects modifications to fixture bytes.</summary>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
