using System.Text;
using AweMultitool.Core.BinaryIO;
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
    public static OmtDirectory Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8)
        {
            throw new InvalidDataException($"OMT file is {data.Length} bytes, too short to hold a header.");
        }

        var version = GetVersion(data);
        var directoryOffset = (int)BigEndian.U32(data, 4);
        var position = directoryOffset;
        if (!BigEndian.IsRangeWithin(position, 4, data.Length))
        {
            throw new InvalidDataException(
                $"OMT directory offset {position} lies outside the {data.Length}-byte file.");
        }

        var typeCount = (int)BigEndian.U32(data, position);
        position += 4;

        var entries = new List<ArchiveEntry>();
        for (var t = 0; t < typeCount; t++)
        {
            if (!BigEndian.IsRangeWithin(position, 8, data.Length))
            {
                throw new InvalidDataException($"OMT directory truncated at chunk type {t}.");
            }

            var type = BigEndian.Tag(data, position);
            var chunkCount = (int)BigEndian.U32(data, position + 4);
            position += 8;

            for (var c = 0; c < chunkCount; c++)
            {
                if (!BigEndian.IsRangeWithin(position, 13, data.Length))
                {
                    throw new InvalidDataException($"OMT directory truncated in chunk type '{type}', entry {c}.");
                }

                var id = BigEndian.I32(data, position);
                var offset = (int)BigEndian.U32(data, position + 4);
                var size = (int)BigEndian.U32(data, position + 8);
                position += 12;

                var name = version >= 2 ? ReadOmString(data, ref position) : $"{type}_{id}";

                if (version >= 3)
                {
                    position += 1; // per-chunk compression; absent in v1 and v2
                }

                if (!BigEndian.IsRangeWithin(offset, size, data.Length))
                {
                    throw new InvalidDataException(
                        $"OMT chunk '{type}/{name}' spans [{offset}, {offset + size}) which lies outside the {data.Length}-byte file.");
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
        if (BigEndian.IsRangeWithin(position, 4, data.Length))
        {
            var freeCount = (int)BigEndian.U32(data, position);
            position += 4;

            if (freeCount < 0 || !BigEndian.IsRangeWithin(position, (long)freeCount * 8, data.Length))
            {
                throw new InvalidDataException(
                    $"OMT free-block list of {freeCount} entries overruns the {data.Length}-byte file.");
            }

            for (var f = 0; f < freeCount; f++)
            {
                var offset = (int)BigEndian.U32(data, position);
                var size = (int)BigEndian.U32(data, position + 4);
                position += 8;

                // A stale range that no longer addresses file content is a corrupt list, not a
                // carve candidate; drop it rather than handing the carver a bad slice.
                if (BigEndian.IsRangeWithin(offset, size, data.Length))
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
    internal static string ReadOmString(ReadOnlySpan<byte> data, ref int position)
    {
        if (!BigEndian.IsRangeWithin(position, 1, data.Length))
        {
            throw new InvalidDataException($"OMT string at {position} runs past the end of the file.");
        }

        var c1 = data[position];

        // A zero length is the whole string: the writer emits only the length byte, so consuming the
        // usual two here would desync the stream. (The reference reader gets this wrong and then reads
        // a negative length; empty names are common, appearing on every mCTy and 0HDR chunk.)
        if (c1 == 0)
        {
            position += 1;
            return "";
        }

        if (!BigEndian.IsRangeWithin(position, 2, data.Length))
        {
            throw new InvalidDataException($"OMT string at {position} runs past the end of the file.");
        }

        var c2 = data[position + 1];

        if (c1 == 0xFF && c2 == 0xFF)
        {
            var length = BigEndian.I32(data, position + 2);
            position += 6;
            if (length < 0 || !BigEndian.IsRangeWithin(position, length, data.Length))
            {
                throw new InvalidDataException($"OMT long string declares {length} characters, which does not fit.");
            }

            var text = Encoding.Latin1.GetString(data.Slice(position, length));
            position += length;
            return text;
        }

        // Legacy form: c1 is the total character count and c2 is already the first character.
        var remaining = c1 - 1;
        position += 2;
        if (!BigEndian.IsRangeWithin(position, remaining, data.Length))
        {
            throw new InvalidDataException($"OMT string declares {c1} characters, which does not fit.");
        }

        var builder = new StringBuilder(c1);
        builder.Append((char)c2);
        for (var i = 0; i < remaining; i++)
        {
            builder.Append((char)data[position + i]);
        }

        position += remaining;
        return builder.ToString();
    }
}