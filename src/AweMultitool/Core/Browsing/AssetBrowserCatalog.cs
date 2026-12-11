using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Formats.Archives;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>Projects a borrowed archive or folder source into the existing asset browser without owning its lifetime.</summary>
/// <remarks>The caller retains its BrowserSession lease through discovery, reads and dependent work. Folder metadata
/// records current paths and lengths; it does not freeze file contents. Archive catalogs and identities remain unchanged.</remarks>
public sealed class AssetBrowserCatalog
{
    /// <summary>The maximum number of loose files admitted before publishing a complete folder catalog.</summary>
    public const int MaximumFolderEntries = 100_000;
    /// <summary>The maximum aggregate UTF-16 path length retained by a folder catalog.</summary>
    public const long MaximumFolderPathCharacters = 16L * 1024 * 1024;
    /// <summary>The exact folder fingerprint inputs; this metadata hash does not identify immutable payload bytes.</summary>
    public const string FolderCatalogFingerprintScope =
        "Length-delimited UTF-8 relative paths and byte lengths in ordinal path order; excludes payload contents.";
    private readonly IArchiveAssetSource? _archive;
    private readonly Dictionary<string, ArchiveCatalogEntry>? _folderEntries;
    private readonly IReadOnlyList<ArchiveCatalogEntry> _catalog;

    /// <summary>Borrows an existing immutable archive catalog without copying descriptors or reading payloads.</summary>
    /// <param name="source">The caller-owned archive.</param>
    private AssetBrowserCatalog(IArchiveAssetSource source, CabinetOmtCatalog? cabinetOmt = null)
    {
        _archive = source;
        Source = source;
        _catalog = source.Catalog;
        CabinetOmt = cabinetOmt;
        SourcePath = source.SourcePath;
        CatalogFingerprint = source.CatalogFingerprint;
    }

    /// <summary>Retains only complete folder metadata, its exact lookup and deterministic metadata fingerprint.</summary>
    /// <param name="source">The caller-owned folder source.</param>
    /// <param name="entries">The completed, path-sorted metadata records.</param>
    /// <param name="fingerprint">The hash of paths and lengths, without a content-immutability claim.</param>
    private AssetBrowserCatalog(FolderAssetSource source, ArchiveCatalogEntry[] entries, string fingerprint)
    {
        Source = source;
        _catalog = Array.AsReadOnly(entries);
        SourcePath = Path.TrimEndingDirectorySeparator(new Uri(source.Id).LocalPath);
        CatalogFingerprint = fingerprint;
        IsFolder = true;
        _folderEntries = entries.ToDictionary(entry => entry.Reference.Path, source.PathComparer);
    }

    /// <summary>The original source, whose ownership stays with the existing browser session and its leases.</summary>
    public IAssetSource Source { get; }
    /// <summary>The existing archive records or complete deterministic loose-file metadata projection.</summary>
    public IReadOnlyList<ArchiveCatalogEntry> Catalog => CabinetOmt?.Entries ?? _catalog;
    internal CabinetOmtCatalog? CabinetOmt { get; }
    /// <summary>The original source path used for display and refresh.</summary>
    public string SourcePath { get; }
    /// <summary>The unchanged archive fingerprint, or a folder metadata hash excluding payload contents.</summary>
    public string CatalogFingerprint { get; }
    /// <summary>Whether the records describe real loose files rather than an archive's file table.</summary>
    public bool IsFolder { get; }
    /// <summary>The original source's display name.</summary>
    public string DisplayName => Source.DisplayName;

    /// <summary>Creates a constant-time, non-owning projection over an opened archive.</summary>
    /// <param name="source">The archive retained by the caller.</param>
    /// <returns>A projection preserving the original catalog objects, references and fingerprint.</returns>
    /// <exception cref="ArgumentNullException">The source is null.</exception>
    public static AssetBrowserCatalog FromArchive(IArchiveAssetSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new AssetBrowserCatalog(source);
    }

    internal static AssetBrowserCatalog FromCabinet(BrowserSnapshot snapshot, InstallShieldAssetSource source) =>
        new(source, new CabinetOmtCatalog(snapshot));

    /// <summary>Enumerates current loose-file metadata without opening payloads, preserving the folder's link policy.</summary>
    /// <param name="source">The existing folder source, retained by a caller-owned lease throughout discovery.</param>
    /// <param name="cancellationToken">Cancels enumeration, output planning and metadata hashing.</param>
    /// <returns>A complete catalog in ordinal relative-path order; partial catalogs never escape.</returns>
    /// <exception cref="ArgumentNullException">The source is null.</exception>
    /// <exception cref="IOException">The source cannot enumerate its file metadata.</exception>
    /// <exception cref="NotSupportedException">The catalog exceeds its entry or aggregate path budget.</exception>
    /// <exception cref="OperationCanceledException">Discovery is canceled; the caller still owns its source and lease.</exception>
    /// <remarks>Call from a background workflow: the source's filesystem enumeration may complete synchronously.</remarks>
    public static Task<AssetBrowserCatalog> CreateFolderAsync(FolderAssetSource source,
        CancellationToken cancellationToken = default) =>
        CreateFolderAsync(source, MaximumFolderEntries, MaximumFolderPathCharacters, cancellationToken);

    /// <summary>Uses smaller admission limits for deterministic tests while retaining the production discovery path.</summary>
    /// <param name="source">The borrowed real folder source.</param>
    /// <param name="maximumEntries">The positive entry budget, no larger than the production limit.</param>
    /// <param name="maximumPathCharacters">The positive aggregate path budget, no larger than the production limit.</param>
    /// <param name="cancellationToken">Cancels enumeration and processing before publication.</param>
    /// <returns>The complete borrowed-source projection.</returns>
    internal static async Task<AssetBrowserCatalog> CreateFolderAsync(FolderAssetSource source,
        int maximumEntries, long maximumPathCharacters, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (maximumEntries is <= 0 or > MaximumFolderEntries) throw new ArgumentOutOfRangeException(nameof(maximumEntries));
        if (maximumPathCharacters is <= 0 or > MaximumFolderPathCharacters)
            throw new ArgumentOutOfRangeException(nameof(maximumPathCharacters));
        cancellationToken.ThrowIfCancellationRequested();
        var files = new List<AssetEntry>();
        long pathCharacters = 0;
        await foreach (var file in source.EnumerateAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (files.Count >= maximumEntries)
                throw new NotSupportedException("The folder exceeds the asset browser's loose-file entry budget.");
            pathCharacters += file.Reference.Path.Length;
            if (pathCharacters > maximumPathCharacters)
                throw new NotSupportedException("The folder exceeds the asset browser's aggregate path budget.");
            if (file.Length is null or < 0)
                throw new InvalidDataException("A loose file does not have a valid metadata length.");
            files.Add(file);
        }
        files.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Reference.Path, right.Reference.Path));
        cancellationToken.ThrowIfCancellationRequested();
        var descriptors = new ArchiveEntry[files.Count];
        for (var index = 0; index < files.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = files[index];
            var separator = file.Reference.Path.LastIndexOf('/');
            descriptors[index] = new ArchiveEntry
            {
                Name = file.Reference.Path[(separator + 1)..],
                Directory = separator < 0 ? string.Empty : file.Reference.Path[..separator],
                Size = file.Length!.Value,
                Volume = 0
            };
        }
        var planned = ArchiveExportPaths.Plan(descriptors, cancellationToken);
        var entries = new ArchiveCatalogEntry[files.Count];
        using var fingerprint = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var index = 0; index < entries.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            entries[index] = new ArchiveCatalogEntry(index, files[index].Reference, descriptors[index],
                planned[index].Path, planned[index].Conflict, isLooseFile: true);
            AppendFingerprint(fingerprint, files[index].Reference.Path, descriptors[index].Size);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var catalog = new AssetBrowserCatalog(source, entries, Convert.ToHexStringLower(fingerprint.GetHashAndReset()));
        cancellationToken.ThrowIfCancellationRequested();
        return catalog;
    }

    /// <summary>Resolves only metadata from this exact source, retaining archive occurrence validation unchanged.</summary>
    /// <param name="reference">The complete original source and path identity.</param>
    /// <returns>The captured record, without reading payload bytes or acquiring ownership.</returns>
    /// <exception cref="ArgumentException">The source is foreign or its path was not cataloged.</exception>
    /// <exception cref="NotSupportedException">A folder reference supplies an occurrence token.</exception>
    public ArchiveCatalogEntry GetEntry(AssetReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (CabinetOmt is not null) return CabinetOmt.GetEntry(reference);
        if (_archive is not null) return _archive.GetEntry(reference);
        if (reference.OccurrenceId is not null)
            throw new NotSupportedException("A loose file cannot carry an archive occurrence token.");
        if (!StringComparer.Ordinal.Equals(reference.SourceId, Source.Id) ||
            !_folderEntries!.TryGetValue(reference.Path, out var entry))
            throw new ArgumentException("The reference does not identify a file in this folder catalog.", nameof(reference));
        return entry;
    }

    /// <summary>Opens an admitted original through its retained source, preserving source containment and link checks.</summary>
    /// <param name="reference">The complete catalog identity.</param>
    /// <param name="cancellationToken">Cancels opening; the stream remains caller-owned.</param>
    /// <returns>The source's original stream, without buffering or creating a replacement source.</returns>
    public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entry = GetEntry(reference);
        if (CabinetOmt is not null) return CabinetOmt.OpenReadAsync(entry.Reference, cancellationToken);
        return Source.OpenReadAsync(entry.Reference, cancellationToken);
    }

    /// <summary>Hashes length-delimited paths and exact metadata lengths without retaining a second complete catalog buffer.</summary>
    /// <param name="hash">The current catalog hash.</param>
    /// <param name="path">One original canonical relative path.</param>
    /// <param name="length">The file length captured by the source enumeration.</param>
    private static void AppendFingerprint(IncrementalHash hash, string path, long length)
    {
        var encoded = Encoding.UTF8.GetBytes(path);
        Span<byte> numbers = stackalloc byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(numbers, encoded.Length);
        BinaryPrimitives.WriteInt64LittleEndian(numbers[4..], length);
        hash.AppendData(numbers);
        hash.AppendData(encoded);
    }
}
