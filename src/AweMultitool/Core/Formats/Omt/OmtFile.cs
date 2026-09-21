using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Core.IO;
using AweMultitool.Core.Formats.Archives;

namespace AweMultitool.Core.Formats.Omt;

/// <summary>
///     Reader for Open Media Toolkit "formatted streams" — the <c>.omt</c> object databases that hold
///     this game's bitmaps, sounds, meshes and materials.
/// </summary>
/// <remarks>
///     Big-endian throughout, a consequence of the format's Macintosh origin. Specification:
///     <c>docs/formats/omt-container.md</c>.
/// </remarks>
public static class OmtFile
{
    /// <summary>Directory chunk type codes seen in this game.</summary>
    public const string CanvasType = "Canv";

    public const string WaveType = "Wave";
    public const string ShapeType = "3DSh";
    public const string MaterialType = "3DMa";
    public const string HeaderType = "0HDR";

    public static bool IsOmt(ReadOnlySpan<byte> header)
    {
        return header.Length >= 8 &&
               (BigEndian.TagEquals(header, 0, "0MFS") ||
                BigEndian.TagEquals(header, 0, "0MF2") ||
                BigEndian.TagEquals(header, 0, "0MF3"));
    }

    public static bool IsOmt(string path)
    {
        Span<byte> header = stackalloc byte[8];
        using var stream = File.OpenRead(path);
        return stream.ReadAtLeast(header, 8, false) == 8 && IsOmt(header);
    }

    /// <summary>Format version: 1 for <c>0MFS</c>, 2 for <c>0MF2</c>, 3 for <c>0MF3</c>.</summary>
    public static int GetVersion(ReadOnlySpan<byte> data)
    {
        return BigEndian.Tag(data, 0) switch
        {
            "0MFS" => 1,
            "0MF2" => 2,
            "0MF3" => 3,
            var other => throw new InvalidDataException($"Not an OMT formatted stream: magic '{other}'.")
        };
    }

    /// <summary>
    ///     Parses the trailing directory. Entry <see cref="ArchiveEntry.Directory" /> carries the chunk
    ///     type code, so <see cref="ArchiveEntry.FullName" /> reads as <c>Canv/triger</c>.
    /// </summary>
    public static IReadOnlyList<ArchiveEntry> GetFileList(ReadOnlySpan<byte> data)
    {
        return Read(data).Entries;
    }

    /// <summary>
    ///     Parses the directory in full, keeping the free-block list and the directory's own extent.
    /// </summary>
    /// <remarks>
    ///     Free blocks are ranges the editor released when a chunk was deleted or rewritten longer. The
    ///     bytes are left in place, so they still hold the superseded payload — see
    ///     <see cref="Archives.OmtCarver" />.
    /// </remarks>
    public static OmtDirectory Read(ReadOnlySpan<byte> data) => ReadCore(new BorrowedBinaryReader(data));

    /// <summary>Reads only the directory and referenced metadata from a borrowed seekable container.</summary>
    /// <param name="source">The container beginning at the current stream position; chunk bodies are not read.</param>
    /// <param name="cancellationToken">Cancels directory entries and bounded metadata reads.</param>
    /// <returns>The same directory, duplicate-name policy and valid free blocks as the span parser.</returns>
    /// <exception cref="InvalidDataException">The directory is malformed or exceeds supported signed 32-bit offsets.</exception>
    /// <remarks>The source remains open and its incoming position is restored on success, failure or cancellation.</remarks>
    public static OmtDirectory Read(Stream source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var reader = new BorrowedBinaryReader(source, cancellationToken);
        var position = source.Position;
        try { return ReadCore(reader); }
        finally { source.Position = position; }
    }

    /// <summary>Parses one directory through bounded random reads without loading referenced asset payloads.</summary>
    /// <param name="reader">The borrowed span or stream with a container-relative origin.</param>
    /// <returns>The original ordered entries, disambiguated names and valid recovery ranges.</returns>
    internal static OmtDirectory ReadCore(BorrowedBinaryReader reader)
    {
        reader.CheckCancellation();
        if (reader.Length > int.MaxValue)
            throw new InvalidDataException("OMT offsets exceed the supported signed 32-bit range.");
        var length = (int)reader.Length;
        if (length < 8)
        {
            throw new InvalidDataException($"OMT file is {length} bytes, too short to hold a header.");
        }

        Span<byte> header = stackalloc byte[8];
        reader.Read(0, header);
        var version = GetVersion(header);
        var directoryOffset = (int)ReadUInt32(reader, 4);
        var position = directoryOffset;
        if (!BigEndian.IsRangeWithin(position, 4, length))
        {
            throw new InvalidDataException(
                $"OMT directory offset {position} lies outside the {length}-byte file.");
        }

        var typeCount = (int)ReadUInt32(reader, position);
        position += 4;

        var entries = new List<ArchiveEntry>();
        for (var t = 0; t < typeCount; t++)
        {
            reader.CheckCancellation();
            if (!BigEndian.IsRangeWithin(position, 8, length))
            {
                throw new InvalidDataException($"OMT directory truncated at chunk type {t}.");
            }

            var type = ReadTag(reader, position);
            var chunkCount = (int)ReadUInt32(reader, position + 4);
            position += 8;

            for (var c = 0; c < chunkCount; c++)
            {
                reader.CheckCancellation();
                if (!BigEndian.IsRangeWithin(position, 13, length))
                {
                    throw new InvalidDataException($"OMT directory truncated in chunk type '{type}', entry {c}.");
                }

                var id = (int)ReadUInt32(reader, position);
                var offset = (int)ReadUInt32(reader, position + 4);
                var size = (int)ReadUInt32(reader, position + 8);
                position += 12;

                var name = version >= 2 ? ReadOmString(reader, ref position) : $"{type}_{id}";

                if (version >= 3)
                {
                    position += 1; // per-chunk compression; absent in v1 and v2
                }

                if (!BigEndian.IsRangeWithin(offset, size, length))
                {
                    throw new InvalidDataException(
                        $"OMT chunk '{type}/{name}' spans [{offset}, {offset + size}) which lies outside the {length}-byte file.");
                }

                entries.Add(new ArchiveEntry
                {
                    Name = string.IsNullOrEmpty(name) ? $"{type}_{id}" : name,
                    Directory = type,
                    Offset = offset,
                    Size = size,
                    Id = id
                });
            }
        }

        // Chunk names are not unique within a type — the database keys on the numeric id, not the
        // name. Extraction needs distinct paths, so suffix any repeat with its chunk id.
        DisambiguateNames(entries);

        // The free-block list follows. Parsing it proves the directory was consumed exactly rather
        // than merely far enough, and its ranges are what the carver reads.
        var freeBlocks = new List<OmtFreeBlock>();
        if (BigEndian.IsRangeWithin(position, 4, length))
        {
            var freeCount = (int)ReadUInt32(reader, position);
            position += 4;

            if (freeCount < 0 || !BigEndian.IsRangeWithin(position, (long)freeCount * 8, length))
            {
                throw new InvalidDataException(
                    $"OMT free-block list of {freeCount} entries overruns the {length}-byte file.");
            }

            for (var f = 0; f < freeCount; f++)
            {
                reader.CheckCancellation();
                var offset = (int)ReadUInt32(reader, position);
                var size = (int)ReadUInt32(reader, position + 4);
                position += 8;

                // A stale range that no longer addresses file content is a corrupt list, not a
                // carve candidate; drop it rather than handing the carver a bad slice.
                if (BigEndian.IsRangeWithin(offset, size, length))
                {
                    freeBlocks.Add(new OmtFreeBlock(offset, size));
                }
            }
        }

        return new OmtDirectory
        {
            Entries = entries,
            FreeBlocks = freeBlocks,
            DirectoryOffset = directoryOffset,
            DirectoryEnd = position
        };
    }

    /// <summary>
    ///     Rewrites duplicate names within a chunk type so every entry maps to a distinct output path.
    /// </summary>
    private static void DisambiguateNames(List<ArchiveEntry> entries)
    {
        var duplicates = entries
            .GroupBy(entry => entry.FullName, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (duplicates.Count == 0)
        {
            return;
        }

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (!duplicates.Contains(entry.FullName))
            {
                continue;
            }

            entries[i] = new ArchiveEntry
            {
                Name = $"{entry.Name}_{entry.Id}",
                Directory = entry.Directory,
                Offset = entry.Offset,
                Size = entry.Size,
                Id = entry.Id
            };
        }
    }

    /// <summary>
    ///     Reads an OMT string: a two-byte <c>FF FF</c> sentinel introduces a 32-bit length, otherwise the
    ///     first byte is the total length and the second is already the first character.
    /// </summary>
    internal static string ReadOmString(ReadOnlySpan<byte> data, ref int position) =>
        ReadOmString(new BorrowedBinaryReader(data), ref position);

    /// <summary>Reads either OMT string representation without buffering unrelated container data.</summary>
    /// <param name="reader">The borrowed data and its container-relative origin.</param>
    /// <param name="position">The existing parser cursor, advanced by exactly the encoded string.</param>
    /// <param name="decodeText">False validates and advances past unused text without allocating it.</param>
    /// <returns>The original Latin-1 characters, or an empty string when only advancing.</returns>
    internal static string ReadOmString(BorrowedBinaryReader reader, ref int position, bool decodeText = true)
    {
        if (!BigEndian.IsRangeWithin(position, 1, reader.Length))
            throw new InvalidDataException($"OMT string at {position} runs past the end of the file.");
        Span<byte> prefix = stackalloc byte[2];
        reader.Read(position, prefix[..1]);
        var c1 = prefix[0];
        if (c1 == 0)
        {
            position += 1;
            return "";
        }
        if (!BigEndian.IsRangeWithin(position, 2, reader.Length))
            throw new InvalidDataException($"OMT string at {position} runs past the end of the file.");
        reader.Read(position, prefix);
        if (c1 == 0xff && prefix[1] == 0xff)
        {
            var length = (int)ReadUInt32(reader, position + 2);
            position += 6;
            if (length < 0 || !BigEndian.IsRangeWithin(position, length, reader.Length))
                throw new InvalidDataException($"OMT long string declares {length} characters, which does not fit.");
            var text = decodeText ? reader.ReadLatin1(position, length) : "";
            position += length;
            return text;
        }
        position += 2;
        var remaining = c1 - 1;
        if (!BigEndian.IsRangeWithin(position, remaining, reader.Length))
            throw new InvalidDataException($"OMT string declares {c1} characters, which does not fit.");
        var shortText = decodeText ? reader.ReadLatin1(position - 1, c1) : "";
        position += remaining;
        return shortText;
    }

    /// <summary>Reads one big-endian directory integer without a payload-sized buffer.</summary>
    /// <param name="reader">The borrowed metadata source.</param>
    /// <param name="offset">The container-relative integer offset.</param>
    /// <returns>The unchanged unsigned 32-bit value.</returns>
    private static uint ReadUInt32(BorrowedBinaryReader reader, int offset)
    {
        Span<byte> bytes = stackalloc byte[4];
        reader.Read(offset, bytes);
        return BigEndian.U32(bytes, 0);
    }

    /// <summary>Reads one directory chunk type through the existing four-character decoder.</summary>
    /// <param name="reader">The borrowed metadata source.</param>
    /// <param name="offset">The container-relative tag offset.</param>
    /// <returns>The original tag spelling, independent of localization.</returns>
    private static string ReadTag(BorrowedBinaryReader reader, int offset)
    {
        Span<byte> bytes = stackalloc byte[4];
        reader.Read(offset, bytes);
        return BigEndian.Tag(bytes, 0);
    }
}
