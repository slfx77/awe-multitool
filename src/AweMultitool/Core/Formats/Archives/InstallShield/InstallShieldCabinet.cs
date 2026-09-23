using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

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
///         Open a cabinet with <see cref="Open" />, which holds the data volumes for the reader's lifetime.
///     </para>
/// </remarks>
public sealed class InstallShieldCabinet : IDisposable
{
    private const uint Signature = 0x28635349; // 'ISc('
    internal const int CommonHeaderSize = 0x18;

    internal const int FlagObfuscated = 0x02;
    internal const int FlagCompressed = 0x04;
    private readonly string _volumeDirectory;

    private readonly Dictionary<int, FileStream> _volumes = [];
    private readonly string _volumeStem;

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

    public void Dispose()
    {
        foreach (var stream in _volumes.Values)
        {
            stream.Dispose();
        }

        _volumes.Clear();
    }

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
    public static InstallShieldCabinet Open(string path)
    {
        var headerPath = FindHeaderVolume(path)
                         ?? throw new FileNotFoundException($"No InstallShield .hdr volume found for '{path}'.");

        return OpenHeader(headerPath, File.ReadAllBytes(headerPath));
    }

    /// <summary>Parses one already-read header snapshot, preserving the caller's allocation and content-identity boundary.</summary>
    internal static InstallShieldCabinet OpenHeader(string headerPath, ReadOnlySpan<byte> header)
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

        return new InstallShieldCabinet(major, entries, headerPath);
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

    /// <summary>Decodes one entry's bytes out of the data volume that holds it.</summary>
    public byte[] ReadEntry(ArchiveEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var expanded = checked((int)entry.Size);
        var volume = OpenVolume(entry.Volume);
        var stored = entry.IsCompressed ? checked((int)entry.CompressedSize) : expanded;

        if (entry.Offset < 0 || entry.Offset > volume.Length || stored > volume.Length - entry.Offset)
        {
            // Version 7 can continue a payload into the next volume, keyed off that volume's own
            // header. No file in the AWE corpus does, so rather than decode an unverified structure
            // this reports the gap instead of guessing at it.
            throw new NotSupportedException(
                $"'{entry.FullName}' continues past the end of volume {entry.Volume}; " +
                $"multi-volume payloads are not implemented.");
        }

        var buffer = new byte[stored];
        volume.Position = entry.Offset;
        volume.ReadExactly(buffer);

        return entry.IsCompressed
            ? InflateBlockChain(buffer, expanded, entry.FullName)
            : buffer;
    }

    private FileStream OpenVolume(int number)
    {
        if (_volumes.TryGetValue(number, out var open))
        {
            return open;
        }

        foreach (var candidate in new[] { $"{_volumeStem}{number}.cab", $"{_volumeStem}{number}.CAB" })
        {
            var full = Path.Combine(_volumeDirectory, candidate);
            if (File.Exists(full))
            {
                var stream = File.OpenRead(full);
                _volumes[number] = stream;
                return stream;
            }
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
        var output = new byte[expandedSize];
        var written = 0;
        var position = 0;

        while (position < stored.Length)
        {
            if (position + 2 > stored.Length)
            {
                throw new InvalidDataException(
                    $"'{entryName}': block chain ended after {written} of {expandedSize} bytes.");
            }

            int blockLength = BinaryPrimitives.ReadUInt16LittleEndian(stored[position..]);
            position += 2;

            if (position + blockLength > stored.Length)
            {
                throw new InvalidDataException(
                    $"'{entryName}': block of {blockLength} bytes at {position} overruns the stored data.");
            }

            using var source = new MemoryStream(stored[position..(position + blockLength)].ToArray(), false);
            using var inflate = new DeflateStream(source, CompressionMode.Decompress);
            int read;
            while (written < expandedSize &&
                   (read = inflate.Read(output.AsSpan(written, expandedSize - written))) > 0)
            {
                written += read;
            }

            if (inflate.ReadByte() != -1)
                throw new InvalidDataException($"'{entryName}': inflated data exceeds the descriptor's {expandedSize} bytes.");

            position += blockLength;
        }

        if (written != expandedSize)
        {
            throw new InvalidDataException(
                $"'{entryName}': inflated {written} bytes but the descriptor declares {expandedSize}.");
        }

        return output;
    }

    internal static string ReadCString(ReadOnlySpan<byte> data, int offset)
    {
        if (offset < 0 || offset >= data.Length)
        {
            throw new InvalidDataException($"String offset {offset} lies outside the header volume.");
        }

        var end = data[offset..].IndexOf((byte)0);
        var slice = end < 0 ? data[offset..] : data.Slice(offset, end);
        return Encoding.Latin1.GetString(slice);
    }
}
