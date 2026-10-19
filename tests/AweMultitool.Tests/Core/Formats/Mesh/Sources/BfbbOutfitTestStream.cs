// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Tests.Core.Formats.Mesh.Sources;

/// <summary>Tracks one fixture cursor and bounded, explicitly configured read or retirement failures.</summary>
internal sealed class BfbbOutfitTestStream : MemoryStream
{
    private readonly IOException? _readFailure;
    private int _remainingDisposalFailures;

    /// <summary>Borrows immutable fixture bytes and configures failures without opening a physical file.</summary>
    internal BfbbOutfitTestStream(byte[] bytes, int disposalFailures = 0, IOException? readFailure = null)
        : base(bytes, writable: false)
    {
        _remainingDisposalFailures = disposalFailures;
        _readFailure = readFailure;
    }

    /// <summary>Whether this exact opened cursor has successfully retired.</summary>
    internal bool Disposed { get; private set; }

    /// <summary>The number of actual retirement attempts, including configured failures.</summary>
    internal int DisposalAttempts { get; private set; }

    /// <summary>Propagates the configured original I/O error before copying any bytes.</summary>
    public override int Read(Span<byte> buffer)
    {
        if (_readFailure is not null) throw _readFailure;
        return base.Read(buffer);
    }

    /// <summary>Preserves the same failure without cycling through MemoryStream's derived-type span fallback.</summary>
    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_readFailure is not null) throw _readFailure;
        return base.Read(buffer, offset, count);
    }

    /// <summary>Preserves cancellation and the same read-error identity on asynchronous probe reads.</summary>
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Read(buffer.Span));
    }

    /// <summary>Fails only the configured number of times, keeping the cursor readable until a retry succeeds.</summary>
    /// <remarks>The inherited asynchronous disposal also reaches this virtual method; failed attempts leave the original stream open.</remarks>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !Disposed)
        {
            DisposalAttempts++;
            if (_remainingDisposalFailures > 0)
            {
                _remainingDisposalFailures--;
                throw new IOException("outfit disposal failed");
            }
            Disposed = true;
        }
        base.Dispose(disposing);
    }

}
