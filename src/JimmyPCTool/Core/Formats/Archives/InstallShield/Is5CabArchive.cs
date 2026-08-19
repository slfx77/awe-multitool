using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using JimmyPCTool.Core.BinaryIO;

namespace JimmyPCTool.Core.Formats.Archives.InstallShield;

/// <summary>
/// Reader for InstallShield 5 cabinets — a header volume (<c>DATA1.HDR</c>) carrying the file table
/// paired with a data volume (<c>DATA1.CAB</c>) carrying the payload.
/// </summary>
/// <remarks>
/// <para>
/// This is not a Microsoft cabinet; it shares neither magic nor structure with <c>.cab</c>. Format
/// specification: <c>docs/formats/installshield5-cab.md</c>.
/// </para>
/// <para>
/// Compressed payloads are a chain of <c>{u16 length, raw DEFLATE block}</c> records. Each block is an
/// independent stream — they do not share a sliding window, so the chain must be inflated block by
/// block and the results concatenated.
/// </para>
/// </remarks>
public static class Is5CabArchive
{
    private const uint Signature = 0x28635349; // 'ISc('
    private const int CommonHeaderSize = 0x18;
    private const int FileDescriptorSize = 0x2A;

    private const int FlagCompressed = 0x04;
    private const int FlagObfuscated = 0x02;

    /// <summary>Cheap magic test used by the type detector.</summary>
    public static bool IsIs5Cab(ReadOnlySpan<byte> header) =>
        header.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(header) == Signature;

    public static bool IsIs5Cab(string path)
    {
        Span<byte> header = stackalloc byte[4];
        using var stream = File.OpenRead(path);
        return stream.ReadAtLeast(header, 4, throwOnEndOfStream: false) == 4 && IsIs5Cab(header);
    }

    /// <summary>
    /// Resolves the header volume for <paramref name="path"/>. Callers may pass either volume; the
    /// sibling is found by swapping the extension.
    /// </summary>
    /// <returns>The header path, or <see langword="null"/> when no <c>.hdr</c> sibling exists.</returns>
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

    /// <summary>Resolves the data volume that holds payload bytes for a given header volume.</summary>
    public static string FindDataVolume(string headerPath)
    {
        var directory = Path.GetDirectoryName(headerPath);
        var stem = Path.GetFileNameWithoutExtension(headerPath);
        foreach (var candidate in new[] { stem + ".cab", stem + ".CAB" })
        {
            var full = string.IsNullOrEmpty(directory) ? candidate : Path.Combine(directory, candidate);
            if (File.Exists(full))
            {
                return full;
            }
        }

        throw new FileNotFoundException(
            $"InstallShield header '{headerPath}' has no matching .cab data volume beside it.");
    }

    public static IReadOnlyList<ArchiveEntry> GetFileList(string path)
    {
        var headerPath = FindHeaderVolume(path)
            ?? throw new FileNotFoundException($"No InstallShield .hdr volume found for '{path}'.");
        return GetFileList(File.ReadAllBytes(headerPath));
    }

    /// <summary>Parses the file table out of an in-memory header volume.</summary>
    public static IReadOnlyList<ArchiveEntry> GetFileList(ReadOnlySpan<byte> header)
    {
        if (!IsIs5Cab(header))
        {
            throw new InvalidDataException("Not an InstallShield cabinet: missing 'ISc(' signature.");
        }

        if (header.Length < CommonHeaderSize)
        {
            throw new InvalidDataException(
                $"InstallShield header is {header.Length} bytes, shorter than the {CommonHeaderSize}-byte common header.");
        }

        var version = BinaryPrimitives.ReadUInt32LittleEndian(header[0x04..]);
        var major = (version >> 12) & 0xF;
        if (major != 5)
        {
            throw new InvalidDataException(
                $"Unsupported InstallShield cabinet major version {major} (only version 5 is implemented).");
        }

        var descriptorOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[0x0C..]);
        if (!BigEndian.IsRangeWithin(descriptorOffset, 0x2C, header.Length))
        {
            throw new InvalidDataException(
                $"Cabinet descriptor offset {descriptorOffset} lies outside the {header.Length}-byte header volume.");
        }

        var descriptor = header[descriptorOffset..];
        var fileTableOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(descriptor[0x0C..]);
        var directoryCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(descriptor[0x1C..]);
        var fileCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(descriptor[0x28..]);

        if (directoryCount < 0 || fileCount < 0)
        {
            throw new InvalidDataException(
                $"Cabinet descriptor declares {directoryCount} directories and {fileCount} files.");
        }

        var tableBase = descriptorOffset + fileTableOffset;
        var slotCount = directoryCount + fileCount;
        if (!BigEndian.IsRangeWithin(tableBase, (long)slotCount * 4, header.Length))
        {
            throw new InvalidDataException(
                $"File table of {slotCount} slots at {tableBase} overruns the {header.Length}-byte header volume.");
        }

        var slots = new int[slotCount];
        for (var i = 0; i < slotCount; i++)
        {
            slots[i] = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[(tableBase + (i * 4))..]);
        }

        var directories = new string[directoryCount];
        for (var i = 0; i < directoryCount; i++)
        {
            directories[i] = ReadCString(header, tableBase + slots[i]);
        }

        var entries = new List<ArchiveEntry>(fileCount);
        for (var i = 0; i < fileCount; i++)
        {
            var p = tableBase + slots[directoryCount + i];
            if (!BigEndian.IsRangeWithin(p, FileDescriptorSize, header.Length))
            {
                throw new InvalidDataException(
                    $"File descriptor {i} at {p} overruns the {header.Length}-byte header volume.");
            }

            var nameOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[p..]);
            var directoryIndex = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[(p + 0x04)..]);
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(header[(p + 0x08)..]);
            var expandedSize = BinaryPrimitives.ReadUInt32LittleEndian(header[(p + 0x0A)..]);
            var compressedSize = BinaryPrimitives.ReadUInt32LittleEndian(header[(p + 0x0E)..]);
            var dataOffset = BinaryPrimitives.ReadUInt32LittleEndian(header[(p + 0x26)..]);

            if ((flags & FlagObfuscated) != 0)
            {
                throw new NotSupportedException(
                    $"File '{ReadCString(header, tableBase + nameOffset)}' is obfuscated, which is not implemented.");
            }

            entries.Add(new ArchiveEntry
            {
                Name = ReadCString(header, tableBase + nameOffset),
                Directory = directoryIndex >= 0 && directoryIndex < directoryCount
                    ? directories[directoryIndex]
                    : "",
                Size = expandedSize,
                CompressedSize = compressedSize,
                Offset = dataOffset,
                IsCompressed = (flags & FlagCompressed) != 0,
            });
        }

        return entries;
    }

    /// <summary>Decodes one entry's bytes out of the data volume.</summary>
    public static byte[] ReadEntry(Stream dataVolume, ArchiveEntry entry)
    {
        ArgumentNullException.ThrowIfNull(dataVolume);
        ArgumentNullException.ThrowIfNull(entry);

        var expanded = checked((int)entry.Size);
        if (!entry.IsCompressed)
        {
            var plain = new byte[expanded];
            dataVolume.Position = entry.Offset;
            dataVolume.ReadExactly(plain);
            return plain;
        }

        var stored = new byte[checked((int)entry.CompressedSize)];
        dataVolume.Position = entry.Offset;
        dataVolume.ReadExactly(stored);
        return InflateBlockChain(stored, expanded, entry.FullName);
    }

    /// <summary>
    /// Inflates the <c>{u16 length, raw DEFLATE block}</c> chain. Each block is an independent stream.
    /// </summary>
    internal static byte[] InflateBlockChain(ReadOnlySpan<byte> stored, int expandedSize, string entryName)
    {
        var output = new byte[expandedSize];
        var written = 0;
        var position = 0;

        while (written < expandedSize)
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

            using var source = new MemoryStream(stored[position..(position + blockLength)].ToArray(), writable: false);
            using var inflate = new DeflateStream(source, CompressionMode.Decompress);
            int read;
            while (written < expandedSize &&
                   (read = inflate.Read(output.AsSpan(written, expandedSize - written))) > 0)
            {
                written += read;
            }

            position += blockLength;
        }

        if (written != expandedSize)
        {
            throw new InvalidDataException(
                $"'{entryName}': inflated {written} bytes but the descriptor declares {expandedSize}.");
        }

        return output;
    }

    private static string ReadCString(ReadOnlySpan<byte> data, int offset)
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
