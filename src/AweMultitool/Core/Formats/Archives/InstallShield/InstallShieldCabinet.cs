using System.Buffers.Binary;
using System.Text;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Archives.InstallShield;

/// <summary>
///     Reader for the InstallShield cabinet family — a header volume (<c>DATA1.HDR</c>) carrying the
///     file table paired with one or more data volumes (<c>DATA1.CAB</c>, <c>DATA2.CAB</c>, …).
/// </summary>
/// <remarks>
///     <para>
///         This is not a Microsoft cabinet; it shares neither magic nor structure with <c>.cab</c>. Two
///         major versions appear across the AWE Games discs and both are supported: version 5
///         (<c>docs/formats/installshield5-cab.md</c>) and version 7
///         (<c>docs/formats/installshield7-cab.md</c>). They differ only in how file descriptors are laid
///         out — the payload codec below is shared.
///     </para>
///     <para>
///         Open a cabinet with <see cref="Open(string)" />. Each <see cref="OpenEntry(ArchiveEntry, CancellationToken)" /> result owns an independent
///         data-volume handle and remains usable after this catalog is disposed.
///     </para>
/// </remarks>
public sealed class InstallShieldCabinet : IDisposable
{
    private const uint Signature = 0x28635349; // 'ISc('
    internal const int CommonHeaderSize = 0x18;

    internal const int FlagObfuscated = 0x02;
    internal const int FlagCompressed = 0x04;
    private readonly string _volumeDirectory;

    private readonly string _volumeStem;
    private bool _disposed;

    private InstallShieldCabinet(
        int majorVersion, IReadOnlyList<ArchiveEntry> entries, string headerPath)
    {
        MajorVersion = majorVersion;
        Entries = entries;
        _volumeDirectory = Path.GetDirectoryName(headerPath) ?? ".";
        _volumeStem = Path.GetFileNameWithoutExtension(headerPath).TrimEnd('0', '1', '2', '3', '4',
            '5', '6', '7', '8', '9');
    }

    /// <summary>Cabinet major version — 5 or 7 in this corpus.</summary>
    public int MajorVersion { get; }

    public IReadOnlyList<ArchiveEntry> Entries { get; }

    /// <summary>Retires new entry admission; caller-owned entry streams retain their independent handles.</summary>
    public void Dispose() => _disposed = true;

    /// <summary>Cheap magic test used by the type detector.</summary>
    public static bool IsCabinet(ReadOnlySpan<byte> header)
    {
        return header.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(header) == Signature;
    }

    public static bool IsCabinet(string path)
    {
        Span<byte> header = stackalloc byte[4];
        using var stream = File.OpenRead(path);
        return stream.ReadAtLeast(header, 4, false) == 4 && IsCabinet(header);
    }

    /// <summary>
    ///     Decodes the major version from the header's version word. The encoding itself is versioned:
    ///     a leading <c>0x01</c> byte selects a nibble field, anything else a hundreds-scaled integer.
    /// </summary>
    public static int ReadMajorVersion(ReadOnlySpan<byte> header)
    {
        if (!IsCabinet(header) || header.Length < CommonHeaderSize)
        {
            throw new InvalidDataException("Not an InstallShield cabinet: missing 'ISc(' signature.");
        }

        var version = BinaryPrimitives.ReadUInt32LittleEndian(header[0x04..]);
        if (version >> 24 == 1)
        {
            return (int)((version >> 12) & 0xF);
        }

        var scaled = (int)(version & 0xFFFF);
        return scaled == 0 ? 0 : scaled / 100;
    }

    /// <summary>
    ///     Opens the cabinet that <paramref name="path" /> belongs to. Either volume may be passed; the
    ///     header is located by stem.
    /// </summary>
    public static InstallShieldCabinet Open(string path) => Open(path, CancellationToken.None);

    /// <summary>Reads the original header through bounded metadata buffers without materializing the header volume.</summary>
    /// <param name="path">Either cabinet volume; the existing stem rules locate its header.</param>
    /// <param name="cancellationToken">Cancels header admission, individual metadata reads and catalog publication.</param>
    /// <returns>The independent parsed catalog; the header handle closes before return.</returns>
    /// <remarks>Only metadata strings and descriptors are retained. The source handle denies write/delete sharing
    /// while parsing, and an extent change fails admission. No browser-specific header limit is added.</remarks>
    public static InstallShieldCabinet Open(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var headerPath = FindHeaderVolume(path)
                         ?? throw new FileNotFoundException($"No InstallShield .hdr volume found for '{path}'.");
        using var header = new FileStream(headerPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return OpenHeader(headerPath, header, cancellationToken);
    }

    /// <summary>Parses one already-read header snapshot, preserving the caller's allocation and content-identity boundary.</summary>
    internal static InstallShieldCabinet OpenHeader(string headerPath, ReadOnlySpan<byte> header) =>
        OpenHeader(headerPath, new BorrowedBinaryReader(header));

    /// <summary>Parses the remaining borrowed header extent and restores the cursor on every outcome.</summary>
    /// <param name="headerPath">The unchanged source identity used to locate payload volumes later.</param>
    /// <param name="header">A readable, seekable header whose owner prevents concurrent mutation.</param>
    /// <param name="cancellationToken">Cancels before reads, between records and before catalog publication.</param>
    /// <returns>The parsed catalog without retaining or closing the borrowed stream.</returns>
    internal static InstallShieldCabinet OpenHeader(string headerPath, Stream header, CancellationToken cancellationToken)
    {
        var reader = new BorrowedBinaryReader(header, cancellationToken);
        var position = header.Position;
        var length = header.Length;
        try
        {
            var result = OpenHeader(headerPath, reader);
            cancellationToken.ThrowIfCancellationRequested();
            if (header.Length != length)
                throw new IOException("The cabinet header changed length while it was being read; refresh before browsing.");
            return result;
        }
        finally { header.Position = position; }
    }

    /// <summary>Dispatches span and stream input through the same version-specific metadata parsers.</summary>
    /// <param name="headerPath">The original identity used by independently opened entry streams.</param>
    /// <param name="header">The bounded borrowed source and its cancellation lifetime.</param>
    /// <returns>The completed source-ordered metadata catalog.</returns>
    private static InstallShieldCabinet OpenHeader(string headerPath, BorrowedBinaryReader header)
    {
        var major = ReadMajorVersion(header);
        var entries = major switch
        {
            5 => Is5CabArchive.ReadFileTable(header),
            6 or 7 => Is7CabArchive.ReadFileTable(header),
            _ => throw new NotSupportedException(
                $"InstallShield cabinet major version {major} is not implemented " +
                $"(versions 5 and 7 are).")
        };

        header.CheckCancellation();
        return new InstallShieldCabinet(major, entries, headerPath);
    }

    /// <summary>Reads only the original common header before selecting a descriptor layout.</summary>
    /// <param name="header">The bounded metadata source; no whole-header copy is made.</param>
    /// <returns>The original nibble- or hundreds-scaled major version.</returns>
    internal static int ReadMajorVersion(BorrowedBinaryReader header)
    {
        header.CheckCancellation();
        if (header.Length < CommonHeaderSize)
            throw new InvalidDataException("Not an InstallShield cabinet: missing 'ISc(' signature.");
        Span<byte> common = stackalloc byte[CommonHeaderSize];
        header.Read(0, common);
        return ReadMajorVersion(common);
    }

    /// <summary>Reads a little-endian table word through a fixed-size borrowed buffer.</summary>
    /// <param name="header">The header source and original cancellation lifetime.</param>
    /// <param name="offset">The validated header-relative word position.</param>
    /// <returns>The original unsigned field bits.</returns>
    internal static uint ReadUInt32(BorrowedBinaryReader header, long offset)
    {
        Span<byte> word = stackalloc byte[4];
        header.Read(offset, word);
        return BinaryPrimitives.ReadUInt32LittleEndian(word);
    }

    /// <summary>
    ///     Resolves the header volume for <paramref name="path" />. Callers may pass either volume; the
    ///     sibling is found by swapping the extension.
    /// </summary>
    /// <returns>The header path, or <see langword="null" /> when no <c>.hdr</c> sibling exists.</returns>
    public static string? FindHeaderVolume(string path)
    {
        if (string.Equals(Path.GetExtension(path), ".hdr", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        var directory = Path.GetDirectoryName(path);
        var stem = Path.GetFileNameWithoutExtension(path);
        foreach (var candidate in new[] { stem + ".hdr", stem + ".HDR" })
        {
            var full = string.IsNullOrEmpty(directory) ? candidate : Path.Combine(directory, candidate);
            if (File.Exists(full))
            {
                return full;
            }
        }

        return null;
    }

    /// <summary>Explicitly materializes one entry; streaming callers should use <see cref="OpenEntry(ArchiveEntry, CancellationToken)" />.</summary>
    public byte[] ReadEntry(ArchiveEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var expanded = checked((int)entry.Size);
        using var source = OpenEntry(entry);
        var output = new byte[expanded];
        source.ReadExactly(output);
        if (source.ReadByte() != -1) throw new InvalidDataException($"'{entry.FullName}': entry exceeds its declared length.");
        return output;
    }

    /// <summary>Opens a caller-owned sequential entry stream without allocating its stored or decoded payload.</summary>
    /// <param name="entry">The parsed descriptor, retaining its original data-volume offset and sizes.</param>
    /// <param name="cancellationToken">Cancellation retained by every read until the returned stream is disposed.</param>
    /// <returns>A readable stream with the declared decoded length and an independent file handle.</returns>
    /// <exception cref="InvalidDataException">A size is negative or the compressed block chain is malformed when read.</exception>
    /// <exception cref="NotSupportedException">The payload spans beyond one supported data volume.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled admission or a later read.</exception>
    /// <exception cref="ObjectDisposedException">This catalog has been retired.</exception>
    public Stream OpenEntry(ArchiveEntry entry, CancellationToken cancellationToken = default) =>
        OpenEntry(entry, null, cancellationToken);

    /// <summary>Opens an independent entry with source-snapshot validation at successful completion.</summary>
    internal Stream OpenEntry(ArchiveEntry entry, Action? validateSource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        var stored = entry.IsCompressed ? entry.CompressedSize : entry.Size;
        if (entry.Size < 0 || stored < 0) throw new InvalidDataException($"'{entry.FullName}': cabinet sizes must be nonnegative.");
        var handle = File.OpenHandle(VolumePath(entry.Volume), FileMode.Open, FileAccess.Read, FileShare.Read,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            var volumeLength = RandomAccess.GetLength(handle);
            if (entry.Offset < 0 || entry.Offset > volumeLength || stored > volumeLength - entry.Offset)
                throw new NotSupportedException(
                    $"'{entry.FullName}' continues past the end of volume {entry.Volume}; " +
                    "multi-volume payloads are not implemented.");
            cancellationToken.ThrowIfCancellationRequested();
            var range = new ReadOnlyFileRangeStream(handle, entry.Offset, stored);
            return new InstallShieldEntryStream(range, entry.IsCompressed, entry.Size, entry.FullName,
                handle, validateSource, cancellationToken);
        }
        catch { handle.Dispose(); throw; }
    }

    /// <summary>Finds the same lower- or upper-case volume name accepted by the original materializing reader.</summary>
    private string VolumePath(int number)
    {
        foreach (var candidate in new[] { $"{_volumeStem}{number}.cab", $"{_volumeStem}{number}.CAB" })
        {
            var full = Path.Combine(_volumeDirectory, candidate);
            if (File.Exists(full)) return full;
        }

        throw new FileNotFoundException(
            $"Data volume {number} ('{_volumeStem}{number}.cab') is missing from '{_volumeDirectory}'.");
    }

    /// <summary>
    ///     Inflates the <c>{u16 length, raw DEFLATE block}</c> chain shared by every cabinet version.
    ///     Each block is an independent stream.
    /// </summary>
    internal static byte[] InflateBlockChain(ReadOnlySpan<byte> stored, int expandedSize, string entryName)
    {
        using var source = new InstallShieldEntryStream(new MemoryStream(stored.ToArray(), writable: false),
            compressed: true, expandedSize, entryName);
        var output = new byte[expandedSize];
        source.ReadExactly(output);
        if (source.ReadByte() != -1) throw new InvalidDataException($"'{entryName}': entry exceeds its declared length.");
        return output;
    }

    internal static string ReadCString(ReadOnlySpan<byte> data, int offset) =>
        ReadCString(new BorrowedBinaryReader(data), offset);

    /// <summary>Reads one Latin-1 table string with bounded reads, retaining the legacy end-of-header terminator.</summary>
    /// <param name="data">The borrowed header; metadata text alone is retained.</param>
    /// <param name="offset">The original header-relative string start.</param>
    /// <returns>The original bytes decoded up to the first NUL, or the end of the header.</returns>
    internal static string ReadCString(BorrowedBinaryReader data, long offset)
    {
        data.CheckCancellation();
        if (offset < 0 || offset >= data.Length)
        {
            throw new InvalidDataException($"String offset {offset} lies outside the header volume.");
        }

        var text = new StringBuilder();
        Span<byte> buffer = stackalloc byte[1024];
        while (offset < data.Length)
        {
            var part = buffer[..(int)Math.Min(buffer.Length, data.Length - offset)];
            data.Read(offset, part);
            var end = part.IndexOf((byte)0);
            text.Append(Encoding.Latin1.GetString(end < 0 ? part : part[..end]));
            if (end >= 0) break;
            offset = checked(offset + part.Length);
        }
        data.CheckCancellation();
        return text.ToString();
    }
}
