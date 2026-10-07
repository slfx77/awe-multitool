using System.Buffers.Binary;
using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Core.IO;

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
    public static IReadOnlyList<ArchiveEntry> ReadFileTable(ReadOnlySpan<byte> header) =>
        ReadFileTable(new BorrowedBinaryReader(header));

    /// <summary>Parses the same original descriptors from borrowed bytes or bounded stream reads.</summary>
    /// <param name="header">The complete header-relative source and its cancellation lifetime.</param>
    /// <returns>Original record order, names, flags and payload extents without retaining header bytes.</returns>
    internal static IReadOnlyList<ArchiveEntry> ReadFileTable(BorrowedBinaryReader header)
    {
        var major = InstallShieldCabinet.ReadMajorVersion(header);
        if (major != 5)
        {
            throw new InvalidDataException(
                $"Cabinet major version {major} is not version 5.");
        }

        var descriptorOffset = unchecked((int)InstallShieldCabinet.ReadUInt32(header, 0x0C));
        if (!BigEndian.IsRangeWithin(descriptorOffset, 0x2C, header.Length))
        {
            throw new InvalidDataException(
                $"Cabinet descriptor offset {descriptorOffset} lies outside the {header.Length}-byte header volume.");
        }

        Span<byte> descriptor = stackalloc byte[0x2C];
        header.Read(descriptorOffset, descriptor);
        var fileTableOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(descriptor[0x0C..]);
        var directoryCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(descriptor[0x1C..]);
        var fileCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(descriptor[0x28..]);

        if (directoryCount < 0 || fileCount < 0)
        {
            throw new InvalidDataException(
                $"Cabinet descriptor declares {directoryCount} directories and {fileCount} files.");
        }

        var tableBase = checked((long)descriptorOffset + fileTableOffset);
        var slotCount = checked((long)directoryCount + fileCount);
        if (!BigEndian.IsRangeWithin(tableBase, checked(slotCount * 4), header.Length))
        {
            throw new InvalidDataException(
                $"File table of {slotCount} slots at {tableBase} overruns the {header.Length}-byte header volume.");
        }

        var directories = new string[directoryCount];
        for (var i = 0; i < directoryCount; i++)
        {
            header.CheckCancellation();
            var slot = unchecked((int)InstallShieldCabinet.ReadUInt32(header, checked(tableBase + (long)i * 4)));
            directories[i] = InstallShieldCabinet.ReadCString(header, checked(tableBase + slot));
        }

        var entries = new List<ArchiveEntry>(fileCount);
        Span<byte> record = stackalloc byte[FileDescriptorSize];
        for (var i = 0; i < fileCount; i++)
        {
            header.CheckCancellation();
            var slot = unchecked((int)InstallShieldCabinet.ReadUInt32(header,
                checked(tableBase + ((long)directoryCount + i) * 4)));
            var p = checked(tableBase + slot);
            if (!BigEndian.IsRangeWithin(p, FileDescriptorSize, header.Length))
            {
                throw new InvalidDataException(
                    $"File descriptor {i} at {p} overruns the {header.Length}-byte header volume.");
            }

            header.Read(p, record);
            var nameOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(record);
            var directoryIndex = (int)BinaryPrimitives.ReadUInt32LittleEndian(record[0x04..]);
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(record[0x08..]);
            var expandedSize = BinaryPrimitives.ReadUInt32LittleEndian(record[0x0A..]);
            var compressedSize = BinaryPrimitives.ReadUInt32LittleEndian(record[0x0E..]);
            var dataOffset = BinaryPrimitives.ReadUInt32LittleEndian(record[0x26..]);

            var name = InstallShieldCabinet.ReadCString(header, checked(tableBase + nameOffset));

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

        header.CheckCancellation();
        return entries;
    }
}
