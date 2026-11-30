using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Browsing;

/// <summary>Browses strict revision-two OMT occurrences without decoding or materializing their payloads.</summary>
/// <remarks>Catalog identities use original all-entry ordinals. Names and signed chunk IDs remain metadata and never
/// collapse distinct occurrences. Directory naming compatibility affects export paths only; reads preserve original bytes.</remarks>
public sealed class OmtAssetSource : IArchiveAssetSource
{
    private readonly SemaphoreSlim _readGate = new(1, 1);
    private readonly Dictionary<string, ArchiveCatalogEntry> _byIdentity;
    private readonly OmtSourceStamp _stamp;
    private int _disposed;

    /// <summary>Parses one complete strict directory and plans stable destinations before any selection or payload read.</summary>
    /// <param name="path">The original local OMT container.</param>
    /// <param name="cancellationToken">Cancels strict parsing, bounded metadata hashing and catalog construction.</param>
    /// <exception cref="NotSupportedException">The revision or strict metadata budget is unsupported.</exception>
    /// <exception cref="InvalidDataException">The directory or a declared source extent is malformed.</exception>
    /// <exception cref="IOException">The file is inaccessible or changes while its catalog is prepared.</exception>
    public OmtAssetSource(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        SourcePath = Path.GetFullPath(path);
        var info = new FileInfo(SourcePath);
        if (!info.Exists) throw new FileNotFoundException("OMT archive source is absent.", SourcePath);
        _stamp = new(SourcePath, info.Length, info.LastWriteTimeUtc);
        using var source = new FileStream(SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.RandomAccess);
        if (source.Length != _stamp.Length) throw new IOException("The OMT source changed before its catalog was read.");
        var directory = OmtFile.ReadStrict(source, cancellationToken);
        FormatVersion = directory.Version;
        CatalogFingerprint = Fingerprint(source, directory, cancellationToken);
        _stamp.Verify();
        Id = "omt:" + new Uri(SourcePath).AbsoluteUri + "#catalog-sha256=" + CatalogFingerprint;
        var outputs = new ArchiveEntry[directory.Entries.Count];
        var originalPathCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < outputs.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            outputs[index] = OutputDescriptor(directory.Entries[index]);
            var original = directory.SourceEntries[index];
            var originalPath = string.Concat(original.Type, '/', original.Name);
            originalPathCounts.TryGetValue(originalPath, out var count);
            originalPathCounts[originalPath] = count + 1;
        }
        var planned = ArchiveExportPaths.Plan(outputs, cancellationToken);
        var catalog = new ArchiveCatalogEntry[outputs.Length];
        _byIdentity = new(StringComparer.Ordinal);
        for (var index = 0; index < catalog.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var original = directory.SourceEntries[index];
            var identity = "records/" + original.Ordinal.ToString("D8", CultureInfo.InvariantCulture);
            var authoredConflict = originalPathCounts[string.Concat(original.Type, '/', original.Name)] > 1;
            catalog[index] = new ArchiveCatalogEntry(index, new AssetReference(Id, identity), directory.Entries[index],
                planned[index].Path, planned[index].Conflict || authoredConflict, original);
            _byIdentity.Add(identity, catalog[index]);
        }
        Catalog = Array.AsReadOnly(catalog);
        cancellationToken.ThrowIfCancellationRequested();
        _stamp.Verify();
    }

    /// <summary>The canonical original container path used for source refresh and filesystem identity checks.</summary>
    public string SourcePath { get; }
    /// <summary>The container extent captured with this catalog, independent of subsequent pathname changes.</summary>
    public long Length => _stamp.Length;
    /// <summary>SHA-256 of the binary container length, original eight-byte header and complete original trailing directory.</summary>
    public string CatalogFingerprint { get; }
    /// <summary>The strictly admitted revision; this adapter currently supports revision two only.</summary>
    public int FormatVersion { get; }
    /// <summary>The archive family used by shared browser presentation.</summary>
    public ArchiveSourceKind Kind => ArchiveSourceKind.Omt;
    /// <summary>Every original occurrence in strict directory order, including empty names and duplicate IDs.</summary>
    public IReadOnlyList<ArchiveCatalogEntry> Catalog { get; }
    /// <summary>The original container location and content-derived directory identity.</summary>
    public string Id { get; }
    /// <summary>The source filename displayed beside the source selector.</summary>
    public string DisplayName => Path.GetFileName(SourcePath);
    /// <summary>Ordinal record paths are case-sensitive and independent of export filename normalization.</summary>
    public StringComparer PathComparer => StringComparer.Ordinal;

    /// <summary>Resolves an exact emitted ordinal reference without falling back to its name, chunk ID or a supplied occurrence token.</summary>
    /// <param name="reference">The complete original source and record-path identity.</param>
    /// <returns>The immutable catalog occurrence with its original OMT metadata.</returns>
    /// <exception cref="NotSupportedException">The reference supplies an unsupported occurrence token.</exception>
    /// <exception cref="ArgumentException">The source or record path is foreign or invented.</exception>
    /// <exception cref="ObjectDisposedException">This source no longer admits operations.</exception>
    public ArchiveCatalogEntry GetEntry(AssetReference reference)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(reference);
        if (reference.OccurrenceId is not null)
            throw new NotSupportedException("OMT record paths already identify exact occurrences; additional occurrence tokens are unsupported.");
        if (!StringComparer.Ordinal.Equals(reference.SourceId, Id) || !_byIdentity.TryGetValue(reference.Path, out var entry))
            throw new ArgumentException("The reference does not identify an occurrence in this OMT source.", nameof(reference));
        return entry;
    }

    /// <summary>Enumerates the immutable source census without opening or decoding payloads.</summary>
    public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        _stamp.Verify();
        var normalized = AssetPath.Normalize(prefix ?? string.Empty);
        foreach (var entry in Catalog)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfDisposed();
            if (!AssetPath.IsWithin(entry.Reference.Path, normalized, PathComparer)) continue;
            var original = entry.OmtEntry!;
            yield return new AssetEntry(entry.Reference, entry.Length, Provenance: string.Create(CultureInfo.InvariantCulture,
                $"{original.Type}/{original.Name} | OMT record {original.Ordinal} | id {original.Id} | offset {original.Offset}"));
        }
        cancellationToken.ThrowIfCancellationRequested();
        _stamp.Verify();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>Admits one independently owned exact raw payload range while serializing source retirement with admission.</summary>
    /// <param name="reference">The exact emitted source record identity.</param>
    /// <param name="cancellationToken">Cancellation retained by the returned stream, including later synchronous reads.</param>
    /// <returns>A caller-owned seekable range stream whose file handle survives retirement of this source.</returns>
    /// <exception cref="NotSupportedException">The occurrence exceeds the explicit stored/decoded read budget.</exception>
    /// <exception cref="IOException">The original filesystem stamp no longer matches.</exception>
    public async ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _readGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entry = GetEntry(reference);
            if (!entry.CanRead) throw new NotSupportedException("The OMT entry exceeds the 256 MiB read limit or has an invalid range.");
            return await OpenRangeAsync(entry.Offset, entry.Length, cancellationToken).ConfigureAwait(false);
        }
        finally { _readGate.Release(); }
    }

    /// <summary>Opens the catalog's complete original container for an exact normalized shape reader.</summary>
    /// <param name="cancellationToken">The retained operation cancellation, also checked by subsequent range reads.</param>
    /// <returns>A caller-owned seekable cursor with the same stamp checks and retirement policy as entry reads.</returns>
    /// <remarks>This internal seam preserves in-container materials and directory ordinals without reopening an
    /// unchecked pathname. The strict parser's container extent limit applies; no payload is buffered in memory.</remarks>
    internal async ValueTask<Stream> OpenContainerReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _readGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            return await OpenRangeAsync(0, _stamp.Length, cancellationToken).ConfigureAwait(false);
        }
        finally { _readGate.Release(); }
    }

    /// <summary>Admits an independent stamped range while the caller holds the source admission gate.</summary>
    private async ValueTask<Stream> OpenRangeAsync(long offset, long length, CancellationToken cancellationToken)
    {
        _stamp.Verify();
        var owner = new FileStream(SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.RandomAccess);
        OmtEntryStream? stream = null;
        try
        {
            stream = new OmtEntryStream(owner, _stamp, offset, length, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            _stamp.Verify();
            return stream;
        }
        catch
        {
            if (stream is not null) await stream.DisposeAsync().ConfigureAwait(false);
            else await owner.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Retires future stream admission exactly once; admitted streams retain their own handles and stamp evidence.</summary>
    public async ValueTask DisposeAsync()
    {
        await _readGate.WaitAsync().ConfigureAwait(false);
        try { Volatile.Write(ref _disposed, 1); }
        finally { _readGate.Release(); }
    }

    /// <summary>Applies the existing Wave extraction extension only to planned output descriptors, never original metadata.</summary>
    private static ArchiveEntry OutputDescriptor(ArchiveEntry entry) => entry.Directory != OmtFile.WaveType ? entry : new ArchiveEntry
    {
        Name = entry.Name + ".wav",
        Directory = entry.Directory,
        Size = entry.Size,
        Offset = entry.Offset,
        Id = entry.Id,
        Volume = entry.Volume,
        IsCompressed = entry.IsCompressed,
        CompressedSize = entry.CompressedSize
    };

    /// <summary>Hashes exact length/header/directory bytes through a fixed 64 KiB buffer, skipping all unrelated asset payloads.</summary>
    /// <remarks>The borrowed cursor's incoming position is restored even after failure; restoration failures retain
    /// the original failure. Payload bytes outside the directory are deliberately excluded from this identity.</remarks>
    internal static string Fingerprint(Stream source, OmtDirectory directory, CancellationToken cancellationToken)
    {
        var position = source.Position;
        string? result = null;
        Exception? failure = null;
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            cancellationToken.ThrowIfCancellationRequested();
            Span<byte> prefix = stackalloc byte[16];
            BinaryPrimitives.WriteInt64BigEndian(prefix[..8], source.Length);
            source.Position = 0;
            source.ReadExactly(prefix[8..]);
            hash.AppendData(prefix);
            source.Position = directory.DirectoryOffset;
            var remaining = directory.DirectoryEnd - directory.DirectoryOffset;
            var buffer = new byte[64 * 1024];
            while (remaining > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var count = Math.Min(remaining, buffer.Length);
                source.ReadExactly(buffer.AsSpan(0, count));
                hash.AppendData(buffer.AsSpan(0, count));
                remaining -= count;
            }
            cancellationToken.ThrowIfCancellationRequested();
            result = Convert.ToHexStringLower(hash.GetHashAndReset());
        }
        catch (Exception readFailure) { failure = readFailure; }
        try { source.Position = position; }
        catch (Exception restoreFailure) { failure = failure is null ? restoreFailure : new AggregateException(failure, restoreFailure); }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        return result!;
    }

    /// <summary>Rejects new source operations after retirement without affecting independently admitted entry streams.</summary>
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
}
