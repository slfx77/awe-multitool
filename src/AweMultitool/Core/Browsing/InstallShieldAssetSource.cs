using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using AweMultitool.Core.Formats.Archives.InstallShield;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Browsing;

/// <summary>Browses exact InstallShield records without extracting the complete installation.</summary>
public sealed class InstallShieldAssetSource : IArchiveAssetSource
{
    /// <summary>Preserves browsing's maximum stored and decoded entry sizes independently of streaming memory use.</summary>
    public const long MaximumEntryBytes = ArchiveCatalogEntry.MaximumEntryBytes;
    /// <summary>Preserves the browsing header extent limit independently of bounded metadata reads.</summary>
    public const long MaximumHeaderBytes = 16L * 1024 * 1024;
    private readonly InstallShieldCabinet _cabinet;
    private readonly SemaphoreSlim _readGate = new(1, 1);
    private readonly Dictionary<string, ArchiveCatalogEntry> _byIdentity;
    private readonly Dictionary<string, (long Length, DateTime Modified)> _stamps;
    private bool _disposed;

    /// <summary>Opens a file-table snapshot; payload volumes are read only when an entry is requested.</summary>
    public InstallShieldAssetSource(string input) : this(input, CancellationToken.None) { }

    /// <summary>Hashes and parses one held header stream without retaining its complete encoded bytes.</summary>
    /// <param name="input">Either original cabinet volume; payloads remain unopened until requested.</param>
    /// <param name="cancellationToken">Cancels header hashing, metadata parsing and catalog publication.</param>
    /// <remarks>The same handle denies write/delete sharing during hashing and parsing, with captured extent and
    /// source stamps checked before publication. This is file-sharing protection, not a filesystem snapshot against
    /// noncooperating external writers on platforms that do not enforce those sharing modes.</remarks>
    public InstallShieldAssetSource(string input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(input);
        var full = Path.GetFullPath(input);
        if (!File.Exists(full)) throw new FileNotFoundException("Archive source is absent.", full);
        HeaderPath = Path.GetFullPath(InstallShieldCabinet.FindHeaderVolume(full)
            ?? throw new NotSupportedException("Explore currently opens InstallShield cabinets with a sibling HDR volume."));
        using var header = new FileStream(HeaderPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var headerLength = header.Length;
        if (headerLength > MaximumHeaderBytes)
            throw new NotSupportedException("Cabinet header exceeds the 16 MiB browsing limit.");
        var headerInfo = new FileInfo(HeaderPath);
        if (headerInfo.Length != headerLength)
            throw new IOException("The cabinet header changed while it was opened; refresh before browsing.");
        _stamps = new Dictionary<string, (long, DateTime)>(StringComparer.Ordinal)
            { [HeaderPath] = (headerLength, headerInfo.LastWriteTimeUtc) };
        HeaderSha256 = ReadHeaderHash(header, headerLength, cancellationToken);
        _cabinet = InstallShieldCabinet.OpenHeader(HeaderPath, header, cancellationToken);
        try
        {
            if (header.Length != headerLength)
                throw new IOException("The cabinet header changed length while it was being read; refresh before browsing.");
            VerifyUnchanged(HeaderPath);
            Id = "installshield:" + new Uri(HeaderPath).AbsoluteUri + "#sha256=" + HeaderSha256;
            var planned = ArchiveExportPaths.Plan(_cabinet.Entries, cancellationToken);
            var catalog = new List<ArchiveCatalogEntry>(_cabinet.Entries.Count);
            for (var index = 0; index < _cabinet.Entries.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var descriptor = _cabinet.Entries[index];
                var identity = "records/" + index.ToString("D8", CultureInfo.InvariantCulture);
                catalog.Add(new ArchiveCatalogEntry(index, new AssetReference(Id, identity), descriptor,
                    planned[index].Path, planned[index].Conflict));
            }
            foreach (var number in _cabinet.Entries.Select(entry => entry.Volume).Distinct())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var volume = FindVolume(number);
                if (volume is null) continue;
                var info = new FileInfo(volume);
                _stamps.Add(volume, (info.Length, info.LastWriteTimeUtc));
            }
            Catalog = catalog.AsReadOnly();
            _byIdentity = catalog.ToDictionary(entry => entry.Reference.Path, StringComparer.Ordinal);
            cancellationToken.ThrowIfCancellationRequested();
            VerifyUnchanged(HeaderPath);
        }
        catch
        {
            _cabinet.Dispose();
            throw;
        }
    }

    /// <summary>The canonical original header path, also used for source refresh.</summary>
    public string HeaderPath { get; }
    /// <summary>The original header's SHA-256, tying catalog positions to one file table.</summary>
    public string HeaderSha256 { get; }
    /// <summary>The cabinet's parsed major version.</summary>
    public int MajorVersion => _cabinet.MajorVersion;
    /// <summary>The original header path shared by archive refresh, previews and output planning.</summary>
    public string SourcePath => HeaderPath;
    /// <summary>The original file-table hash, without reading or hashing every payload.</summary>
    public string CatalogFingerprint => HeaderSha256;
    /// <summary>The declared InstallShield major revision.</summary>
    public int FormatVersion => MajorVersion;
    /// <summary>The archive family interpreted by this decoder.</summary>
    public ArchiveSourceKind Kind => ArchiveSourceKind.InstallShield;
    /// <summary>The original records in file-table order, including duplicate paths.</summary>
    public IReadOnlyList<ArchiveCatalogEntry> Catalog { get; }
    /// <summary>The header location and content identity.</summary>
    public string Id { get; }
    /// <summary>The archive name shown in the source header.</summary>
    public string DisplayName => Path.GetFileName(HeaderPath);
    /// <summary>Record identities are ordinal even when authored filenames differ only by case.</summary>
    public StringComparer PathComparer => StringComparer.Ordinal;

    /// <summary>Returns the exact record for a reference from this source, rejecting foreign or invented identities.</summary>
    /// <param name="reference">The source and record-path identity emitted by this cabinet catalog.</param>
    /// <returns>The retained descriptor for the exact original record.</returns>
    /// <exception cref="NotSupportedException">The reference supplies an unsupported occurrence token.</exception>
    public ArchiveCatalogEntry GetEntry(AssetReference reference)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(reference);
        if (reference.OccurrenceId is not null)
            throw new NotSupportedException("This cabinet source does not support occurrence-qualified asset references.");
        if (!StringComparer.Ordinal.Equals(reference.SourceId, Id) ||
            !_byIdentity.TryGetValue(reference.Path, out var entry))
            throw new ArgumentException("The reference does not identify a record in this cabinet.", nameof(reference));
        return entry;
    }

    /// <summary>Enumerates metadata in original record order without opening payload streams.</summary>
    public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        var normalized = AssetPath.Normalize(prefix ?? string.Empty);
        foreach (var entry in Catalog)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (AssetPath.IsWithin(entry.Reference.Path, normalized, PathComparer))
                yield return new AssetEntry(entry.Reference, entry.Length,
                    Provenance: $"{entry.OriginalPath} | record {entry.Index} | volume {entry.Volume} | offset {entry.Offset}");
        }
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>Opens one sequential record with an independent caller-owned file handle and bounded decoding.</summary>
    /// <remarks>The 256 MiB browsing policy remains unchanged. Returned streams survive source retirement,
    /// retain the supplied cancellation token, and verify snapshot stamps before reporting complete output.</remarks>
    public async ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _readGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entry = GetEntry(reference);
            if (!entry.CanRead) throw new NotSupportedException("The entry exceeds the 256 MiB stored/decoded read limit or has an invalid range.");
            var volume = FindVolume(entry.Volume)
                ?? throw new FileNotFoundException($"Cabinet volume {entry.Volume} is absent.");
            VerifyUnchanged(HeaderPath);
            VerifyUnchanged(volume);
            var stream = _cabinet.OpenEntry(entry.Descriptor, () =>
            {
                VerifyUnchanged(HeaderPath);
                VerifyUnchanged(volume);
            }, cancellationToken);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                VerifyUnchanged(HeaderPath);
                VerifyUnchanged(volume);
                return stream;
            }
            catch { await stream.DisposeAsync().ConfigureAwait(false); throw; }
        }
        finally { _readGate.Release(); }
    }

    /// <summary>Retires new stream admission; already returned streams retain their own file handles until disposed.</summary>
    public async ValueTask DisposeAsync()
    {
        await _readGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            _disposed = true;
            _cabinet.Dispose();
        }
        finally { _readGate.Release(); }
    }

    /// <summary>Uses the same lower/upper-case volume naming rules as the existing cabinet reader.</summary>
    private string? FindVolume(int number)
    {
        var stem = Path.GetFileNameWithoutExtension(HeaderPath).TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        foreach (var extension in new[] { ".cab", ".CAB" })
        {
            var candidate = Path.Combine(Path.GetDirectoryName(HeaderPath)!, stem + number.ToString(CultureInfo.InvariantCulture) + extension);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>Requires refresh after ordinary file replacement, growth or timestamp changes.</summary>
    private void VerifyUnchanged(string path)
    {
        var current = new FileInfo(path);
        if (!_stamps.TryGetValue(path, out var stamp) || !current.Exists ||
            current.Length != stamp.Length || current.LastWriteTimeUtc != stamp.Modified)
            throw new IOException("The cabinet source changed after it was opened; refresh it before reading entries.");
    }

    /// <summary>Hashes the exact held header extent through one fixed buffer and restores its incoming cursor.</summary>
    /// <param name="stream">The original header handle, held against write/delete sharing until parsing completes.</param>
    /// <param name="length">The admitted complete extent, already within the existing 16 MiB browser limit.</param>
    /// <param name="cancellationToken">Cancels before and between bounded reads and before returning the digest.</param>
    /// <returns>The original lowercase SHA-256 used in source and record identities.</returns>
    private static string ReadHeaderHash(FileStream stream, long length, CancellationToken cancellationToken)
    {
        var position = stream.Position;
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[64 * 1024];
            var remaining = length;
            while (remaining > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = stream.Read(buffer.AsSpan(0, (int)Math.Min(buffer.Length, remaining)));
                if (read == 0) throw new EndOfStreamException("The cabinet header ended before its captured extent.");
                hash.AppendData(buffer, 0, read);
                remaining -= read;
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (stream.ReadByte() != -1 || stream.Length != length)
                throw new IOException("The cabinet header grew while it was being read; refresh before browsing.");
            cancellationToken.ThrowIfCancellationRequested();
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }
        finally { stream.Position = position; }
    }
}
