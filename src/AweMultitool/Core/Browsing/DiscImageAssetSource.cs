using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.DiscImage;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Media.Discs;

namespace AweMultitool.Core.Browsing;

/// <summary>Browses exact ISO9660 occurrences while one shared image owner supplies independent sector streams.</summary>
/// <remarks>Callers retain a browser lease until all returned streams finish. Source replacement cancels the
/// snapshot but does not close its image until the final lease retires. No payload is read during catalog admission.</remarks>
public sealed class DiscImageAssetSource : IArchiveAssetSource
{
    /// <summary>The versioned logical-catalog and input-stamp schema used by <see cref="CatalogFingerprint"/>.</summary>
    public const string CatalogFingerprintScope = "awt-iso9660-logical-catalog-v1";
    private readonly object _admissionGate = new();
    private readonly Iso9660Image _image;
    private readonly Dictionary<string, ArchiveCatalogEntry> _byIdentity;
    private readonly DiscImageSourceStamp[] _stamps;
    private bool _disposed;

    /// <summary>Resolves the selected image or CUE once and publishes its complete logical file catalog.</summary>
    /// <param name="path">The selected original image or CUE path retained for refresh.</param>
    /// <param name="cancellationToken">Cancels resolution, directory scanning and catalog construction.</param>
    /// <exception cref="IOException">An input is absent or changes during admission.</exception>
    /// <exception cref="InvalidDataException">The shared image reader rejects its directory metadata.</exception>
    public DiscImageAssetSource(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        SourcePath = Path.GetFullPath(path);
        var selected = DiscImageSourceStamp.Capture(SourcePath);
        ImagePath = Path.GetFullPath(DiscImageArchive.ResolveImagePath(SourcePath, cancellationToken));
        var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        _stamps = string.Equals(SourcePath, ImagePath, pathComparison)
            ? [selected] : [selected, DiscImageSourceStamp.Capture(ImagePath)];
        var image = Iso9660Image.Open(ImagePath, cancellationToken);
        try
        {
            VerifyUnchanged();
            CatalogFingerprint = Fingerprint(image.Entries, cancellationToken);
            Id = "iso9660:" + new Uri(SourcePath).AbsoluteUri + "#logical-catalog-sha256=" + CatalogFingerprint;
            var descriptors = new ArchiveEntry[image.Entries.Count];
            for (var index = 0; index < descriptors.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entry = image.Entries[index];
                descriptors[index] = new ArchiveEntry
                {
                    Name = entry.Name,
                    Directory = entry.Directory,
                    Size = entry.Length,
                    Offset = entry.Sector
                };
            }
            var planned = ArchiveExportPaths.Plan(descriptors, cancellationToken);
            var catalog = new ArchiveCatalogEntry[descriptors.Length];
            _byIdentity = new(StringComparer.Ordinal);
            for (var index = 0; index < catalog.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var identity = "records/" + index.ToString("D8", CultureInfo.InvariantCulture);
                catalog[index] = new ArchiveCatalogEntry(index, new AssetReference(Id, identity), descriptors[index],
                    planned[index].Path, planned[index].Conflict, discSector: image.Entries[index].Sector);
                _byIdentity.Add(identity, catalog[index]);
            }
            Catalog = Array.AsReadOnly(catalog);
            cancellationToken.ThrowIfCancellationRequested();
            VerifyUnchanged();
            _image = image;
        }
        catch { image.Dispose(); throw; }
    }

    /// <summary>The canonical selected path, preserving a selected CUE rather than replacing it with its track.</summary>
    public string SourcePath { get; }
    /// <summary>The resolved image opened once for this snapshot; CUE refresh resolves its current track again.</summary>
    public string ImagePath { get; }
    /// <summary>SHA-256 of a versioned, length-prefixed logical catalog and input paths, lengths and UTC timestamps.</summary>
    /// <remarks>This is not a digest of raw ISO directory bytes or file payloads. Ordinary input changes are also
    /// checked before and after reads; deliberately preserved file lengths and timestamps are outside that check.</remarks>
    public string CatalogFingerprint { get; }
    /// <summary>Zero means the shared reader does not expose a numeric format revision.</summary>
    public int FormatVersion => 0;
    /// <summary>The application-owned ISO9660 image family.</summary>
    public ArchiveSourceKind Kind => ArchiveSourceKind.DiscImage;
    /// <summary>All original file occurrences in authored directory order, including duplicates and empty files.</summary>
    public IReadOnlyList<ArchiveCatalogEntry> Catalog { get; }
    /// <summary>The selected location and logical snapshot fingerprint, independent of export names.</summary>
    public string Id { get; }
    /// <summary>The selected image or CUE filename.</summary>
    public string DisplayName => Path.GetFileName(SourcePath);
    /// <summary>Ordinal record identities remain case-sensitive even when authored paths collide.</summary>
    public StringComparer PathComparer => StringComparer.Ordinal;

    /// <summary>Resolves only a source identity and ordinal originally emitted by this catalog.</summary>
    /// <param name="reference">The exact source and record identity, with no extra occurrence token.</param>
    /// <returns>The original immutable occurrence.</returns>
    /// <exception cref="NotSupportedException">An occurrence qualifier is supplied.</exception>
    /// <exception cref="ArgumentException">The source or record identity is foreign.</exception>
    /// <exception cref="ObjectDisposedException">Source admission has retired.</exception>
    public ArchiveCatalogEntry GetEntry(AssetReference reference)
    {
        lock (_admissionGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentNullException.ThrowIfNull(reference);
            if (reference.OccurrenceId is not null)
                throw new NotSupportedException("Disc record paths already identify exact occurrences; extra occurrence tokens are unsupported.");
            if (!StringComparer.Ordinal.Equals(reference.SourceId, Id) || !_byIdentity.TryGetValue(reference.Path, out var entry))
                throw new ArgumentException("The reference does not identify an occurrence in this disc source.", nameof(reference));
            return entry;
        }
    }

    /// <summary>Enumerates the logical catalog without opening any payload; prefixes address ordinal record paths.</summary>
    public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var normalized = AssetPath.Normalize(prefix ?? string.Empty);
        CheckEnumeration(cancellationToken);
        VerifyUnchanged();
        foreach (var entry in Catalog)
        {
            CheckEnumeration(cancellationToken);
            if (AssetPath.IsWithin(entry.Reference.Path, normalized, PathComparer))
                yield return new AssetEntry(entry.Reference, entry.Length, Provenance: string.Create(CultureInfo.InvariantCulture,
                    $"{entry.OriginalPath} | ISO9660 record {entry.Index} | logical sector {entry.Offset}"));
        }
        CheckEnumeration(cancellationToken);
        VerifyUnchanged();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>Opens a seekable exact payload using the retained image without reopening or reparsing it.</summary>
    /// <param name="reference">The complete original source and record identity.</param>
    /// <param name="cancellationToken">Cancellation retained by the shared stream throughout reads and seeks.</param>
    /// <returns>A caller-owned stream borrowing the image while its caller retains the source lease.</returns>
    /// <exception cref="NotSupportedException">The occurrence exceeds the interactive 256 MiB read policy.</exception>
    /// <exception cref="IOException">The selected CUE or resolved image changed since admission.</exception>
    public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_admissionGate)
        {
            var entry = GetEntry(reference);
            if (!entry.CanRead) throw new NotSupportedException("The disc entry exceeds the 256 MiB read limit or has an invalid range.");
            VerifyUnchanged();
            var stream = _image.OpenEntry(_image.Entries[entry.Index], cancellationToken);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                VerifyUnchanged();
                return ValueTask.FromResult<Stream>(new DiscImageSnapshotStream(stream, VerifyUnchanged));
            }
            catch { stream.Dispose(); throw; }
        }
    }

    /// <summary>Serializes retirement with stream admission and closes the image after its browser leases finish.</summary>
    public ValueTask DisposeAsync()
    {
        lock (_admissionGate)
        {
            if (_disposed) return ValueTask.CompletedTask;
            _disposed = true;
            _image.Dispose();
        }
        return ValueTask.CompletedTask;
    }

    /// <summary>Checks enumeration admission without filesystem I/O or holding a lock across a yielded row.</summary>
    private void CheckEnumeration(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (_admissionGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }
    }

    /// <summary>Checks both the selected CUE and its resolved track, without following a changed CUE.</summary>
    private void VerifyUnchanged()
    {
        foreach (var stamp in _stamps) stamp.Verify();
    }

    /// <summary>Hashes unambiguous logical metadata incrementally, never buffering or reading image payloads.</summary>
    private string Fingerprint(IReadOnlyList<Iso9660Entry> entries, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendText(hash, CatalogFingerprintScope);
        AppendNumber(hash, _stamps.Length);
        foreach (var stamp in _stamps)
        {
            AppendText(hash, stamp.Path);
            AppendNumber(hash, stamp.Length);
            AppendNumber(hash, stamp.ModifiedUtc.Ticks);
        }
        AppendNumber(hash, entries.Count);
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            AppendText(hash, entry.Directory);
            AppendText(hash, entry.Name);
            AppendNumber(hash, entry.Length);
            AppendNumber(hash, entry.Sector);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Appends a fixed-width little-endian integer to the versioned logical fingerprint.</summary>
    private static void AppendNumber(IncrementalHash hash, long value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
        hash.AppendData(bytes);
    }

    /// <summary>Appends UTF-8 metadata preceded by its fixed-width byte count.</summary>
    private static void AppendText(IncrementalHash hash, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        AppendNumber(hash, bytes.LongLength);
        hash.AppendData(bytes);
    }
}
