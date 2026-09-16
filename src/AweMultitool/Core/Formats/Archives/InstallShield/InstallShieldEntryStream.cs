using System.Buffers.Binary;
using System.IO.Compression;

namespace AweMultitool.Core.Formats.Archives.InstallShield;

/// <summary>Reads one owned cabinet range with at most one ushort-sized compressed block in memory.</summary>
/// <remarks>Reads and disposal on this instance must not overlap. Other entry streams have independent cursors.
/// Closing a partially consumed entry does not drain it. Exact decoded-length validation completes before the
/// final nonempty read returns; compressed blocks are independent raw-DEFLATE streams.</remarks>
internal sealed class InstallShieldEntryStream : Stream
{
    private const int MaximumRead = 64 * 1024;
    private readonly Stream _stored;
    private readonly IDisposable? _sourceOwner;
    private readonly bool _compressed;
    private readonly long _length;
    private readonly string _name;
    private readonly CancellationToken _sourceCancellation;
    private readonly Action? _validateSource;
    private readonly byte[] _header = new byte[2];
    private readonly byte[] _probe = new byte[1];
    private byte[]? _block;
    private DeflateStream? _inflate;
    private long _position;
    private bool _complete;
    private bool _disposed;

    /// <summary>Takes ownership of a seekable stored range and optional underlying file-handle owner.</summary>
    /// <param name="stored">The exact stored range, initially positioned at zero; no neighboring bytes are accessible.</param>
    /// <param name="compressed">Whether the stored range is a sequence of length-prefixed DEFLATE blocks.</param>
    /// <param name="length">The nonnegative declared decoded length.</param>
    /// <param name="name">The authored entry path for format diagnostics.</param>
    /// <param name="cancellationToken">Cancellation retained throughout the returned stream's lifetime.</param>
    /// <param name="sourceOwner">Optional owner released after the stored view is disposed.</param>
    /// <param name="validateSource">Optional snapshot stamp validation before returning the final bytes or EOF.</param>
    internal InstallShieldEntryStream(Stream stored, bool compressed, long length, string name,
        IDisposable? sourceOwner = null, Action? validateSource = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (!stored.CanRead || !stored.CanSeek || stored.Position != 0)
            throw new ArgumentException("A cabinet entry requires a readable stored range positioned at zero.", nameof(stored));
        if (!compressed && stored.Length != length)
            throw new InvalidDataException($"'{name}': stored length disagrees with the uncompressed descriptor.");
        _stored = stored;
        _sourceOwner = sourceOwner;
        _compressed = compressed;
        _length = length;
        _name = name;
        _sourceCancellation = cancellationToken;
        _validateSource = validateSource;
    }

    /// <summary>Gets whether this stream remains readable.</summary>
    public override bool CanRead => !_disposed;
    /// <summary>Gets false; decoded cabinet streams are sequential and do not silently replay compressed data.</summary>
    public override bool CanSeek => false;
    /// <summary>Gets false because cabinet payloads are read-only.</summary>
    public override bool CanWrite => false;
    /// <summary>Gets the descriptor's decoded length without allocating or decoding the payload.</summary>
    public override long Length { get { ThrowIfDisposed(); return _length; } }
    /// <summary>Gets the number of decoded bytes consumed; setting a sequential cursor is unsupported.</summary>
    public override long Position
    {
        get { ThrowIfDisposed(); return _position; }
        set => throw new NotSupportedException("Cabinet entry streams do not seek.");
    }

    /// <summary>Reads a validated array segment under the entry's retained cancellation token.</summary>
    public override int Read(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        return Read(buffer.AsSpan(offset, count));
    }

    /// <summary>Reads at most 64 KiB, retaining decompressor state and checking exact length at completion.</summary>
    public override int Read(Span<byte> buffer)
    {
        CheckRead();
        if (buffer.IsEmpty) return 0;
        int read;
        if (!_compressed)
        {
            read = _stored.Read(buffer[..ReadSize(buffer.Length)]);
            _position += read;
        }
        else
        {
            if (_position == _length)
            {
                ValidateEnd();
                CheckRead();
                _validateSource?.Invoke();
                return 0;
            }
            while (true)
            {
                EnsureBlock();
                read = _inflate!.Read(buffer[..ReadSize(buffer.Length)]);
                if (read > 0) break;
                FinishBlock();
            }
            _position += read;
            if (_position == _length) ValidateEnd();
        }
        CheckRead();
        if (_position == _length) _validateSource?.Invoke();
        return read;
    }

    /// <summary>Reads one decoded byte without a payload-sized allocation.</summary>
    public override int ReadByte()
    {
        Span<byte> value = stackalloc byte[1];
        return Read(value) == 0 ? -1 : value[0];
    }

    /// <summary>Reads an array segment with both operation and retained source cancellation.</summary>
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    /// <summary>Performs bounded asynchronous file reads and decompression without materializing an entire entry.</summary>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CheckRead();
        if (buffer.IsEmpty) return 0;
        using var linked = cancellationToken.CanBeCanceled && _sourceCancellation.CanBeCanceled &&
                           cancellationToken != _sourceCancellation
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _sourceCancellation) : null;
        var token = linked?.Token ?? (cancellationToken.CanBeCanceled ? cancellationToken : _sourceCancellation);
        int read;
        if (!_compressed)
        {
            read = await _stored.ReadAsync(buffer[..ReadSize(buffer.Length)], token).ConfigureAwait(false);
            _position += read;
        }
        else
        {
            if (_position == _length)
            {
                await ValidateEndAsync(token).ConfigureAwait(false);
                CheckRead();
                _validateSource?.Invoke();
                return 0;
            }
            while (true)
            {
                await EnsureBlockAsync(token).ConfigureAwait(false);
                var inflate = _inflate ?? throw new InvalidOperationException("The cabinet block decoder was not initialized.");
                read = await inflate.ReadAsync(buffer[..ReadSize(buffer.Length)], token).ConfigureAwait(false);
                if (read > 0) break;
                FinishBlock();
            }
            _position += read;
            if (_position == _length) await ValidateEndAsync(token).ConfigureAwait(false);
        }
        token.ThrowIfCancellationRequested();
        CheckRead();
        if (_position == _length) _validateSource?.Invoke();
        return read;
    }

    /// <summary>Clamps each read by the caller's buffer, remaining declared bytes, and cancellation interval.</summary>
    private int ReadSize(int requested) => (int)Math.Min(Math.Min(requested, MaximumRead), _length - _position);

    /// <summary>Opens one bounded compressed block or reports premature stored-range exhaustion.</summary>
    private void EnsureBlock()
    {
        _sourceCancellation.ThrowIfCancellationRequested();
        if (_inflate is not null) return;
        if (_stored.Length - _stored.Position < 2) throw Invalid($"block chain ended after {_position} of {_length} bytes");
        _stored.ReadExactly(_header);
        var length = BlockLength();
        _block ??= new byte[ushort.MaxValue];
        _stored.ReadExactly(_block.AsSpan(0, length));
        OpenBlock(length);
    }

    /// <summary>Asynchronously reads one bounded stored block and starts its independent DEFLATE decoder.</summary>
    private async ValueTask EnsureBlockAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_inflate is not null) return;
        if (_stored.Length - _stored.Position < 2) throw Invalid($"block chain ended after {_position} of {_length} bytes");
        await _stored.ReadExactlyAsync(_header, cancellationToken).ConfigureAwait(false);
        var length = BlockLength();
        _block ??= new byte[ushort.MaxValue];
        await _stored.ReadExactlyAsync(_block.AsMemory(0, length), cancellationToken).ConfigureAwait(false);
        OpenBlock(length);
    }

    /// <summary>Rejects a block extending outside this entry before reading its compressed bytes.</summary>
    private int BlockLength()
    {
        var length = BinaryPrimitives.ReadUInt16LittleEndian(_header);
        if (length > _stored.Length - _stored.Position)
            throw Invalid($"block of {length} bytes at {_stored.Position} overruns the stored data");
        return length;
    }

    /// <summary>Starts a decoder over the reused bounded compressed buffer without copying it.</summary>
    private void OpenBlock(int length) =>
        _inflate = new DeflateStream(new MemoryStream(_block!, 0, length, writable: false), CompressionMode.Decompress);

    /// <summary>Releases the exhausted block decoder while retaining the reusable compressed buffer.</summary>
    private void FinishBlock()
    {
        _inflate?.Dispose();
        _inflate = null;
    }

    /// <summary>Checks all remaining block headers and refuses output beyond the descriptor before reporting completion.</summary>
    private void ValidateEnd()
    {
        while (!_complete)
        {
            _sourceCancellation.ThrowIfCancellationRequested();
            if (_inflate is not null)
            {
                if (_inflate.ReadByte() != -1) throw Invalid($"inflated data exceeds the descriptor's {_length} bytes");
                FinishBlock();
            }
            if (_stored.Position == _stored.Length) _complete = true;
            else EnsureBlock();
        }
    }

    /// <summary>Asynchronously validates the stored tail before a final decoded read can be accepted.</summary>
    private async ValueTask ValidateEndAsync(CancellationToken cancellationToken)
    {
        while (!_complete)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_inflate is not null)
            {
                if (await _inflate.ReadAsync(_probe, cancellationToken).ConfigureAwait(false) != 0)
                    throw Invalid($"inflated data exceeds the descriptor's {_length} bytes");
                FinishBlock();
            }
            if (_stored.Position == _stored.Length) _complete = true;
            else await EnsureBlockAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Checks disposal and retained cancellation without repeatedly querying filesystem metadata.</summary>
    private void CheckRead()
    {
        ThrowIfDisposed();
        _sourceCancellation.ThrowIfCancellationRequested();
    }

    /// <summary>Rejects operations after the stream and its independent file handle have been released.</summary>
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>Creates an entry-specific malformed-chain diagnostic.</summary>
    private InvalidDataException Invalid(string detail) => new($"'{_name}': {detail}.");

    /// <summary>Releases this stream's decoder, stored view, and independent source handle without reading further.</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            try { FinishBlock(); }
            finally
            {
                try { _stored.Dispose(); }
                finally { _sourceOwner?.Dispose(); }
            }
        }
        base.Dispose(disposing);
    }

    /// <summary>Does nothing for a readable stream while still checking disposal.</summary>
    public override void Flush() => ThrowIfDisposed();
    /// <summary>Rejects repositioning of the sequential decoder.</summary>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("Cabinet entry streams do not seek.");
    /// <summary>Rejects modifications of the source length.</summary>
    public override void SetLength(long value) => throw new NotSupportedException("Cabinet entry streams are read-only.");
    /// <summary>Rejects modifications of source bytes.</summary>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("Cabinet entry streams are read-only.");
}
