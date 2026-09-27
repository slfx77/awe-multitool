// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Supplies one tracked sibling occurrence, optionally relocating its directory beyond a virtual zero-filled gap.</summary>
internal sealed class GrannyStreamedCompanionFixture : IAssetSource
{
    private readonly byte[] _prefix;
    private readonly byte[] _directory;
    private readonly long _length;
    private readonly long _readableLength;
    private readonly bool _seekable;
    private readonly int _origin;
    private readonly Action? _beforeFirstRead;

    /// <summary>Retains only small fixture segments while exposing their complete logical container extent.</summary>
    /// <param name="bytes">An independently authored complete small container.</param>
    /// <param name="seekable">Whether the opened stream supports random access.</param>
    /// <param name="relocatedDirectory">An optional new directory offset, leaving payload offsets unchanged.</param>
    /// <param name="readableLength">An optional early EOF while metadata continues to report the original extent.</param>
    /// <param name="beforeFirstRead">An optional callback at the first admitted payload read.</param>
    /// <param name="origin">The incoming seekable stream position before its container payload.</param>
    /// <param name="unknownLength">Whether metadata omits the sibling's length for forward-only compatibility coverage.</param>
    internal GrannyStreamedCompanionFixture(byte[] bytes, bool seekable = true, int? relocatedDirectory = null,
        long? readableLength = null, Action? beforeFirstRead = null, int origin = 0, bool unknownLength = false)
    {
        DirectoryOffset = bytes.Length >= 8 ? BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(4)) : 0;
        if (relocatedDirectory is { } relocated)
        {
            _prefix = bytes[..DirectoryOffset];
            _directory = bytes[DirectoryOffset..];
            if (relocated < _prefix.Length) throw new ArgumentOutOfRangeException(nameof(relocatedDirectory));
            DirectoryOffset = relocated;
            BinaryPrimitives.WriteInt32BigEndian(_prefix.AsSpan(4), relocated);
            _length = (long)relocated + _directory.Length;
        }
        else
        {
            _prefix = bytes;
            _directory = [];
            _length = bytes.LongLength;
        }
        _readableLength = readableLength ?? _length;
        _seekable = seekable;
        _origin = origin;
        _beforeFirstRead = beforeFirstRead;
        Model = new ModelSourceItem(this, new AssetEntry(new AssetReference(Id, "models/body.grn"), 0));
        Sibling = new AssetEntry(new AssetReference(Id, "models/body.omt", "bundle:12"), unknownLength ? null : _length);
    }

    public string Id => "granny-streamed-fixture";
    public string DisplayName => "Granny streamed companion fixture";
    public StringComparer PathComparer => StringComparer.Ordinal;
    internal ModelSourceItem Model { get; }
    internal AssetEntry Sibling { get; }
    internal int DirectoryOffset { get; }
    internal int OpenCount { get; private set; }
    internal bool Disposed { get; private set; }
    internal TrackedStream? OpenedStream { get; private set; }

    /// <summary>Enumerates the model and its exact sibling without touching either payload.</summary>
    public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(Disposed, this);
        var directory = prefix is null ? string.Empty : AssetPath.Normalize(prefix).TrimEnd('/') + "/";
        if (Model.Reference.Path.StartsWith(directory, StringComparison.Ordinal)) yield return Model.Entry;
        if (Sibling.Reference.Path.StartsWith(directory, StringComparison.Ordinal)) yield return Sibling;
    }

    /// <summary>Transfers a newly opened stream to the reader while keeping this source borrowed.</summary>
    public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(Disposed, this);
        if (reference != Sibling.Reference) throw new ArgumentException("Only the registered sibling may be opened.", nameof(reference));
        OpenCount++;
        OpenedStream = new TrackedStream(this);
        return ValueTask.FromResult<Stream>(OpenedStream);
    }

    /// <summary>Hashes independently authored segments and their virtual padding without opening the reader's source.</summary>
    internal string ComputeSha256(CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(_prefix);
        var zeros = new byte[64 * 1024];
        for (var remaining = _length - _prefix.Length - _directory.Length; remaining > 0;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = (int)Math.Min(zeros.Length, remaining);
            hash.AppendData(zeros.AsSpan(0, count));
            remaining -= count;
        }
        hash.AppendData(_directory);
        cancellationToken.ThrowIfCancellationRequested();
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Records source retirement independently of the stream ownership transferred to its reader.</summary>
    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }

    /// <summary>Exposes small stored segments and virtual padding while counting directory reads and retirement.</summary>
    internal sealed class TrackedStream(GrannyStreamedCompanionFixture owner) : Stream
    {
        private long _position = owner._origin;
        private bool _readStarted;
        internal int Disposals { get; private set; }
        internal long BytesRead { get; private set; }
        internal long DirectoryBytesRead { get; private set; }
        public override bool CanRead => Disposals == 0;
        public override bool CanSeek => owner._seekable && Disposals == 0;
        public override bool CanWrite => false;
        public override long Length => owner._seekable ? owner._length + owner._origin : throw new NotSupportedException();
        public override long Position
        {
            get => owner._seekable ? _position : throw new NotSupportedException();
            set
            {
                ObjectDisposedException.ThrowIf(Disposals != 0, this);
                if (!owner._seekable) throw new NotSupportedException();
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                _position = value;
            }
        }

        /// <summary>Reads only intersecting stored segments, synthesizing the intervening bytes as zeros.</summary>
        public override int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(Disposals != 0, this);
            if (!_readStarted)
            {
                _readStarted = true;
                owner._beforeFirstRead?.Invoke();
            }
            var count = (int)Math.Min(buffer.Length, Math.Max(0, owner._readableLength + owner._origin - _position));
            var destination = buffer[..count];
            destination.Clear();
            CopySegment(owner._prefix, owner._origin, destination);
            CopySegment(owner._directory, owner.DirectoryOffset + owner._origin, destination);
            DirectoryBytesRead += Math.Max(0,
                Math.Min(_position + count, owner._length + owner._origin) - Math.Max(_position, owner.DirectoryOffset + owner._origin));
            _position += count;
            BytesRead += count;
            return count;
        }

        /// <summary>Preserves the span implementation's accounting for array callers.</summary>
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        /// <summary>Copies the intersection of a retained segment with the current requested range.</summary>
        private void CopySegment(byte[] segment, long offset, Span<byte> destination)
        {
            var start = Math.Max(_position, offset);
            var end = Math.Min(_position + destination.Length, offset + segment.Length);
            if (end <= start) return;
            segment.AsSpan(checked((int)(start - offset)), checked((int)(end - start)))
                .CopyTo(destination[checked((int)(start - _position))..]);
        }

        /// <summary>Completes nonseekable staging reads without an additional whole-input allocation.</summary>
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Read(buffer.Span));
        }

        /// <summary>Moves within the virtual container without materializing its unused ranges.</summary>
        public override long Seek(long offset, SeekOrigin origin)
        {
            Position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => checked(_position + offset),
                SeekOrigin.End => checked(Length + offset),
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };
            return Position;
        }

        /// <summary>Records one ownership release while allowing idempotent reader disposal.</summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing && Disposals == 0) Disposals++;
            base.Dispose(disposing);
        }

        /// <summary>Has no buffered writes to flush.</summary>
        public override void Flush() { }
        /// <summary>Rejects changes to the synthetic source extent.</summary>
        public override void SetLength(long value) => throw new NotSupportedException();
        /// <summary>Rejects writes to the immutable fixture.</summary>
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
