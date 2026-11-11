// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Tests.Core.Operations;

/// <summary>Retains the actual opened fixture cursor until configurable read/disposal failures have retired.</summary>
internal sealed class ArchiveBfbbPreviewStream : Stream
{
    private readonly Stream _input;
    private readonly IOException? _readFailure;
    private int _remainingFailures;

    /// <summary>Takes ownership of the original opened stream without copying or replacing its payload.</summary>
    /// <param name="input">The exact catalog-opened cursor.</param>
    /// <param name="disposalFailures">Number of explicit retirement attempts that must fail before releasing the cursor.</param>
    /// <param name="readFailure">Optional original error thrown before any child bytes are consumed.</param>
    internal ArchiveBfbbPreviewStream(Stream input, int disposalFailures, IOException? readFailure)
    { _input = input; _remainingFailures = disposalFailures; _readFailure = readFailure; }

    /// <summary>Counts actual retirement attempts; failures retain the original cursor.</summary>
    internal int DisposalAttempts { get; private set; }
    /// <summary>Counts bytes actually consumed, distinguishing bounded header preflight from payload decoding.</summary>
    internal long BytesRead { get; private set; }
    /// <inheritdoc />
    public override bool CanRead => _input.CanRead;
    /// <inheritdoc />
    public override bool CanSeek => _input.CanSeek;
    /// <inheritdoc />
    public override bool CanWrite => false;
    /// <inheritdoc />
    public override long Length => _input.Length;
    /// <inheritdoc />
    public override long Position { get => _input.Position; set => _input.Position = value; }
    /// <inheritdoc />
    public override void Flush() => _input.Flush();
    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin) => _input.Seek(offset, origin);
    /// <inheritdoc />
    public override void SetLength(long value) => throw new NotSupportedException();
    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    /// <summary>Preserves the original configured read failure or reads the original catalog cursor.</summary>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    /// <summary>Checks the child error before consuming or copying any original bytes.</summary>
    public override int Read(Span<byte> buffer)
    {
        if (_readFailure is not null) throw _readFailure;
        var read = _input.Read(buffer);
        BytesRead += read;
        return read;
    }
    /// <summary>Honors the actual request token and the same deterministic child read failure.</summary>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_readFailure is not null) throw _readFailure;
        var read = await _input.ReadAsync(buffer, cancellationToken);
        BytesRead += read;
        return read;
    }
    /// <summary>Keeps the original stream open until the configured retirement failures have been observed.</summary>
    /// <param name="disposing">Whether managed stream ownership is being retired.</param>
    /// <remarks>The inherited asynchronous disposal also reaches this virtual method; failed attempts leave the original stream open.</remarks>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DisposalAttempts++;
            if (_remainingFailures > 0)
            {
                _remainingFailures--;
                throw new IOException("outfit disposal failed");
            }
            _input.Dispose();
        }
        base.Dispose(disposing);
    }
}
