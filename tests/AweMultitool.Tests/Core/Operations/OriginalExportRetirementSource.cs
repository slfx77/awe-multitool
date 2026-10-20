// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Owns a real archive source while exposing one real cursor with controlled read and close failures.</summary>
internal sealed class OriginalExportRetirementSource(IArchiveAssetSource source, AssetReference failedReference,
    Exception? readFailure, IOException closeFailure, List<string> order, int closeFailures = 1,
    Action<CancellationToken>? afterFirstRead = null, Action? beforeSourceDispose = null) : IArchiveAssetSource
{
    private RetirementCursor? _cursor;
    private bool _disposed;

    internal int CloseAttempts => _cursor?.CloseAttempts ?? 0;
    internal bool IsCursorClosed => _cursor?.Closed ?? false;
    internal int DisposeAttempts { get; private set; }
    internal int Opens { get; private set; }
    public string Id => source.Id;
    public string DisplayName => source.DisplayName;
    public string SourcePath => source.SourcePath;
    public string CatalogFingerprint => source.CatalogFingerprint;
    public int FormatVersion => source.FormatVersion;
    public ArchiveSourceKind Kind => source.Kind;
    public StringComparer PathComparer => source.PathComparer;
    public IReadOnlyList<ArchiveCatalogEntry> Catalog => source.Catalog;

    public ArchiveCatalogEntry GetEntry(AssetReference reference)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return source.GetEntry(reference);
    }

    public IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
        CancellationToken cancellationToken = default) => source.EnumerateAsync(prefix, cancellationToken);

    public async ValueTask<Stream> OpenReadAsync(AssetReference reference,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Opens++;
        if (reference == failedReference && _cursor is not null)
        {
            throw new InvalidOperationException("The failed export must not reopen its original cursor.");
        }
        var input = await source.OpenReadAsync(reference, cancellationToken).ConfigureAwait(false);
        if (reference != failedReference)
        {
            order.Add("later-open");
            return input;
        }
        _cursor = new RetirementCursor(input, readFailure, closeFailure, order, closeFailures, afterFirstRead);
        return _cursor;
    }

    /// <summary>Retires only the original source; cursor retry belongs to the captured Shared owner.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }
        DisposeAttempts++;
        order.Add("source-dispose");
        beforeSourceDispose?.Invoke();
        await source.DisposeAsync().ConfigureAwait(false);
        _disposed = true;
    }

    /// <summary>Fragments actual archive reads and leaves the real cursor open when its controlled close fails.</summary>
    private sealed class RetirementCursor(Stream input, Exception? readFailure, IOException closeFailure,
        List<string> order, int closeFailures, Action<CancellationToken>? afterFirstRead) : Stream
    {
        private bool _readAny;
        internal int CloseAttempts { get; private set; }
        internal bool Closed { get; private set; }
        public override bool CanRead => !Closed && input.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_readAny)
            {
                afterFirstRead?.Invoke(cancellationToken);
            }
            if (_readAny && readFailure is not null)
            {
                throw readFailure;
            }
            var count = await input.ReadAsync(buffer[..Math.Min(buffer.Length, 2)], cancellationToken).ConfigureAwait(false);
            _readAny |= count > 0;
            return count;
        }

        public override async ValueTask DisposeAsync()
        {
            if (Closed)
            {
                return;
            }
            CloseAttempts++;
            if (CloseAttempts <= closeFailures)
            {
                order.Add("cursor-close-failed");
                throw closeFailure;
            }
            await input.DisposeAsync().ConfigureAwait(false);
            Closed = true;
            order.Add("cursor-close");
            GC.SuppressFinalize(this);
        }

        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
