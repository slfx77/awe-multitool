using System.Buffers.Binary;
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Archives.InstallShield;

/// <summary>
///     File-table reader for InstallShield cabinet major version 7. Format specification:
///     <c>docs/formats/installshield7-cab.md</c>.
/// </summary>
/// <remarks>
///     Version 5 reaches each file descriptor through the same offset array that carries the directory
///     names. Version 7 does not: descriptors are a flat, fixed-stride array beginning immediately after
///     the directory-name offsets, and their sizes and offsets are 64-bit. Everything else — the common
///     header, the directory-name table, the DEFLATE block chain — is unchanged, which is why only the
///     table reader is version-specific.
/// </remarks>
public static class Is7CabArchive
{
    private const int FileDescriptorSize = 0x57;

    /// <summary>Parses the file table out of an in-memory header volume.</summary>
    public static IReadOnlyList<ArchiveEntry> ReadFileTable(ReadOnlySpan<byte> header)
    {
        var major = InstallShieldCabinet.ReadMajorVersion(header);
        if (major is not (6 or 7))
        {
            throw new InvalidDataException(
                $"Cabinet major version {major} is not version 7.");
        }

        var descriptorOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[0x0C..]);
        if (!BigEndian.IsRangeWithin(descriptorOffset, 0x30, header.Length))
        {
            throw new InvalidDataException(
                $"Cabinet descriptor offset {descriptorOffset} lies outside the {header.Length}-byte header volume.");
        }

        var descriptor = header[descriptorOffset..];
        var fileTableOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(descriptor[0x0C..]);
        var directoryCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(descriptor[0x1C..]);
        var fileCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(descriptor[0x28..]);
        var fileTableOffset2 = (int)BinaryPrimitives.ReadUInt32LittleEndian(descriptor[0x2C..]);

        if (directoryCount < 0 || fileCount < 0)
        {
            throw new InvalidDataException(
                $"Cabinet descriptor declares {directoryCount} directories and {fileCount} files.");
        }

        var tableBase = descriptorOffset + fileTableOffset;
        if (!BigEndian.IsRangeWithin(tableBase, (long)directoryCount * 4, header.Length))
        {
            throw new InvalidDataException(
                $"Directory table of {directoryCount} slots at {tableBase} overruns the " +
                $"{header.Length}-byte header volume.");
        }

        var directories = new string[directoryCount];
        for (var i = 0; i < directoryCount; i++)
        {
            var slot = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[(tableBase + i * 4)..]);
            directories[i] = InstallShieldCabinet.ReadCString(header, tableBase + slot);
        }

        var descriptorBase = tableBase + fileTableOffset2;
        if (!BigEndian.IsRangeWithin(descriptorBase, (long)fileCount * FileDescriptorSize, header.Length))
        {
            throw new InvalidDataException(
                $"File descriptors for {fileCount} files at {descriptorBase} overrun the " +
                $"{header.Length}-byte header volume.");
        }

        var entries = new List<ArchiveEntry>(fileCount);
        for (var i = 0; i < fileCount; i++)
        {
            var p = descriptorBase + i * FileDescriptorSize;
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(header[p..]);
            var expandedSize = BinaryPrimitives.ReadUInt64LittleEndian(header[(p + 0x02)..]);
            var compressedSize = BinaryPrimitives.ReadUInt64LittleEndian(header[(p + 0x0A)..]);
            var dataOffset = BinaryPrimitives.ReadUInt64LittleEndian(header[(p + 0x12)..]);
            var nameOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[(p + 0x3A)..]);
            int directoryIndex = BinaryPrimitives.ReadUInt16LittleEndian(header[(p + 0x3E)..]);
            int volume = BinaryPrimitives.ReadUInt16LittleEndian(header[(p + 0x55)..]);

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
                Size = (long)expandedSize,
                CompressedSize = (long)compressedSize,
                Offset = (long)dataOffset,
                IsCompressed = (flags & InstallShieldCabinet.FlagCompressed) != 0,
                // A descriptor with LINK_PREVIOUS at +0x54 is a de-duplicated alias, but in every
                // disc examined its own offset, sizes and volume are identical to its target's, so
                // reading it in place needs no link traversal.
                Volume = volume == 0 ? 1 : volume
            });
        }

        return entries;
    }
}