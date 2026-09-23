using System.Buffers.Binary;
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Archives.InstallShield;

/// <summary>
///     File-table reader for InstallShield cabinet major version 5. Format specification:
///     <c>docs/formats/installshield5-cab.md</c>.
/// </summary>
/// <remarks>
///     Version 5 reaches every file descriptor through the same offset array that carries the directory
///     names, and its sizes and offsets are 32-bit. Compare <see cref="Is7CabArchive" />, which is the
///     same format with a different descriptor layout; the payload codec is shared and lives on
///     <see cref="InstallShieldCabinet" />.
/// </remarks>
public static class Is5CabArchive
{
    private const int FileDescriptorSize = 0x2A;

    /// <summary>Parses the file table out of an in-memory header volume.</summary>
    public static IReadOnlyList<ArchiveEntry> ReadFileTable(ReadOnlySpan<byte> header)
    {
        var major = InstallShieldCabinet.ReadMajorVersion(header);
        if (major != 5)
        {
            throw new InvalidDataException(
                $"Cabinet major version {major} is not version 5.");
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
            slots[i] = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[(tableBase + i * 4)..]);
        }

        var directories = new string[directoryCount];
        for (var i = 0; i < directoryCount; i++)
        {
            directories[i] = InstallShieldCabinet.ReadCString(header, tableBase + slots[i]);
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

            var name = InstallShieldCabinet.ReadCString(header, tableBase + nameOffset);

            if ((flags & InstallShieldCabinet.FlagObfuscated) != 0)
            {
                throw new NotSupportedException(
                    $"File '{name}' is obfuscated, which is not implemented.");
            }

            entries.Add(new ArchiveEntry
            {
                Name = name,
                Directory = directoryIndex >= 0 && directoryIndex < directoryCount
                    ? directories[directoryIndex]
                    : "",
                Size = expandedSize,
                CompressedSize = compressedSize,
                Offset = dataOffset,
                IsCompressed = (flags & InstallShieldCabinet.FlagCompressed) != 0
            });
        }

        return entries;
    }
}