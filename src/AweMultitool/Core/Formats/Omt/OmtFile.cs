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
    /// <summary>The aggregate strict census limit across header, type, entry and free-block records.</summary>
    public const int MaximumStrictDirectoryRecords = 65536;
    /// <summary>The largest original name accepted by strict reading, in Latin-1 characters.</summary>
    public const int MaximumStrictNameCharacters = 1024 * 1024;
    /// <summary>The aggregate original-name character budget for one strict directory.</summary>
    public const int MaximumStrictTotalNameCharacters = 8 * 1024 * 1024;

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

    /// <summary>Reads original binding names without applying extraction's duplicate-name suffixes.</summary>
    /// <param name="source">Borrowed seekable container positioned at its first byte.</param>
    /// <param name="cancellationToken">Cancels record traversal and bounded name reads.</param>
    /// <returns>The legacy revision and range interpretation with bounded original binding names, allowing callers to reject ambiguity.</returns>
    /// <remarks>Regular browsing and extraction retain their existing disambiguated paths. This adapter does not
    /// claim the stricter revision-two source census. It applies that census's record and name budgets before
    /// retaining metadata while keeping legacy revision and free-block interpretation.</remarks>
    internal static OmtDirectory ReadOriginalNames(Stream source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        var reader = new BorrowedBinaryReader(source, cancellationToken);
        var position = source.Position;
        try { return ReadCore(reader, new OmtDirectorySourceCapture(cancellationToken), preserveOriginalNames: true); }
        finally { source.Position = position; }
    }

    /// <summary>Reads a complete revision-two source directory, retaining original occurrences and its raw record census.</summary>
    /// <param name="data">The borrowed complete container; payload bodies are not decoded or copied.</param>
    /// <param name="cancellationToken">Cancels record traversal and bounded name decoding.</param>
    /// <returns>Validated source records alongside the unchanged legacy extraction-name projection.</returns>
    /// <exception cref="InvalidDataException">A count, name, extent or required trailing directory record is malformed.</exception>
    /// <exception cref="NotSupportedException">The revision or metadata budget is unsupported; compressed v3 is not admitted.</exception>
    public static OmtDirectory ReadStrict(ReadOnlySpan<byte> data, CancellationToken cancellationToken = default) =>
        ReadStrictCore(new BorrowedBinaryReader(data), cancellationToken);

    /// <summary>Reads strict source metadata from a borrowed seekable container without reopening a path or consuming payloads.</summary>
    /// <param name="source">The complete container beginning at the stream's incoming position.</param>
    /// <param name="cancellationToken">Cancels bounded reads and directory traversal.</param>
    /// <returns>A strict revision-two directory with original names, signed IDs and exact occurrence ordinals.</returns>
    /// <exception cref="InvalidDataException">Required metadata or an extent is malformed.</exception>
    /// <exception cref="NotSupportedException">The revision or bounded metadata profile is unsupported.</exception>
    /// <remarks>The stream stays open and its incoming position is restored after success, failure or cancellation.</remarks>
    public static OmtDirectory ReadStrict(Stream source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var reader = new BorrowedBinaryReader(source, cancellationToken);
        var position = source.Position;
        try { return ReadStrictCore(reader, cancellationToken); }
        finally { source.Position = position; }
    }

    /// <summary>Uses the existing parser with strict capture and consistent malformed-input failures.</summary>
    private static OmtDirectory ReadStrictCore(BorrowedBinaryReader reader, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try { return ReadCore(reader, new OmtDirectorySourceCapture(cancellationToken)); }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or OverflowException or EndOfStreamException)
        {
            throw new InvalidDataException("The OMT source directory contains a truncated or unrepresentable field.", exception);
        }
    }

    /// <summary>Parses one directory through bounded random reads without loading referenced asset payloads.</summary>
    /// <param name="reader">The borrowed span or stream with a container-relative origin.</param>
    /// <param name="capture">Optional metadata census and budget; null preserves unbounded legacy metadata retention.</param>
    /// <param name="preserveOriginalNames">Retains texture-binding names and legacy revision interpretation while applying supplied metadata budgets.</param>
    /// <returns>The original ordered entries, disambiguated names and valid recovery ranges.</returns>
    internal static OmtDirectory ReadCore(BorrowedBinaryReader reader, OmtDirectorySourceCapture? capture = null,
        bool preserveOriginalNames = false)
    {
        capture?.CheckCancellation();
        reader.CheckCancellation();
        var strictSource = capture is not null && !preserveOriginalNames;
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
        if (strictSource && version != 2)
            throw new NotSupportedException("Strict OMT source reading supports 0MF2 only; 0MFS and 0MF3 compression require separate source admission.");
        capture?.Record(OmtDirectoryRecordKind.Header, 0, 8);
        var directoryOffset = (int)ReadUInt32(reader, 4);
        var position = directoryOffset;
        if (!BigEndian.IsRangeWithin(position, 4, length) || strictSource && position < 8)
        {
            throw new InvalidDataException(
                $"OMT directory offset {position} lies outside the {length}-byte file.");
        }

        var typeCount = (int)ReadUInt32(reader, position);
        position += 4;
        capture?.ValidateCount(typeCount, position, 8, length);
        var typeCountOrdinal = capture?.Record(OmtDirectoryRecordKind.TypeCount, position - 4, 4, parent: 0, count: typeCount);

        var entries = new List<ArchiveEntry>();
        for (var t = 0; t < typeCount; t++)
        {
            capture?.CheckCancellation();
            reader.CheckCancellation();
            if (!BigEndian.IsRangeWithin(position, 8, length))
            {
                throw new InvalidDataException($"OMT directory truncated at chunk type {t}.");
            }

            var type = ReadTag(reader, position);
            var chunkCount = (int)ReadUInt32(reader, position + 4);
            position += 8;
            capture?.ValidateCount(chunkCount, position, 13, length);
            var typeOrdinal = capture?.Record(OmtDirectoryRecordKind.TypeHeader, position - 8, 8,
                parent: typeCountOrdinal, count: chunkCount, type: type);

            for (var c = 0; c < chunkCount; c++)
            {
                capture?.CheckCancellation();
                reader.CheckCancellation();
                var recordOffset = position;
                if (!BigEndian.IsRangeWithin(position, 13, length))
                {
                    throw new InvalidDataException($"OMT directory truncated in chunk type '{type}', entry {c}.");
                }

                var id = (int)ReadUInt32(reader, position);
                var offset = (int)ReadUInt32(reader, position + 4);
                var size = (int)ReadUInt32(reader, position + 8);
                position += 12;

                var name = version >= 2 ? ReadOmString(reader, ref position, capture: capture) : $"{type}_{id}";

                if (version >= 3)
                {
                    position += 1; // per-chunk compression; absent in v1 and v2
                }

                if (!BigEndian.IsRangeWithin(offset, size, length))
                {
                    throw new InvalidDataException(
                        $"OMT chunk '{type}/{name}' spans [{offset}, {offset + size}) which lies outside the {length}-byte file.");
                }

                capture?.Entry(t, c, type, id, name, offset, size, recordOffset, position - recordOffset, typeOrdinal!.Value);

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
        capture?.CheckCancellation();
        if (!preserveOriginalNames) DisambiguateNames(entries);
        capture?.CheckCancellation();

        // The free-block list follows. Parsing it proves the directory was consumed exactly rather
        // than merely far enough, and its ranges are what the carver reads.
        var freeBlocks = new List<OmtFreeBlock>();
        if (strictSource && !BigEndian.IsRangeWithin(position, 4, length))
            throw new InvalidDataException("The strict OMT directory is missing its free-block count.");
        if (BigEndian.IsRangeWithin(position, 4, length))
        {
            var freeCount = (int)ReadUInt32(reader, position);
            position += 4;
            capture?.ValidateCount(freeCount, position, 8, length);
            var freeCountOrdinal = capture?.Record(OmtDirectoryRecordKind.FreeBlockCount, position - 4, 4,
                parent: 0, count: freeCount);

            if (freeCount < 0 || !BigEndian.IsRangeWithin(position, (long)freeCount * 8, length))
            {
                throw new InvalidDataException(
                    $"OMT free-block list of {freeCount} entries overruns the {length}-byte file.");
            }

            for (var f = 0; f < freeCount; f++)
            {
                capture?.CheckCancellation();
                reader.CheckCancellation();
                var offset = (int)ReadUInt32(reader, position);
                var size = (int)ReadUInt32(reader, position + 4);
                position += 8;
                if (strictSource && !BigEndian.IsRangeWithin(offset, size, length))
                    throw new InvalidDataException("A strict OMT free-block extent lies outside its original container.");
                capture?.Record(OmtDirectoryRecordKind.FreeBlock, position - 8, 8,
                    parent: freeCountOrdinal, freeBlock: f);

                // A stale range that no longer addresses file content is a corrupt list, not a
                // carve candidate; drop it rather than handing the carver a bad slice.
                if (BigEndian.IsRangeWithin(offset, size, length))
                {
                    freeBlocks.Add(new OmtFreeBlock(offset, size));
                }
            }
        }

        if (strictSource && position != length)
            throw new InvalidDataException("The strict OMT trailing directory does not consume the complete container extent.");
        capture?.CheckCancellation();

        return new OmtDirectory
        {
            Version = version,
            IsStrictSourceRead = strictSource,
            SourceEntries = capture?.Entries ?? [],
            SourceCensus = capture?.Records ?? [],
            Entries = capture is null ? entries : entries.AsReadOnly(),
            FreeBlocks = capture is null ? freeBlocks : freeBlocks.AsReadOnly(),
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
    /// <param name="capture">Optional strict source-name retention and character budget.</param>
    /// <returns>The original Latin-1 characters, or an empty string when only advancing.</returns>
    internal static string ReadOmString(BorrowedBinaryReader reader, ref int position, bool decodeText = true,
        OmtDirectorySourceCapture? capture = null)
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
            if (capture is not null && !BigEndian.IsRangeWithin(position, 6, reader.Length))
                throw new InvalidDataException("The strict OMT long-name prefix is truncated.");
            var length = (int)ReadUInt32(reader, position + 2);
            position += 6;
            if (length < 0 || !BigEndian.IsRangeWithin(position, length, reader.Length))
                throw new InvalidDataException($"OMT long string declares {length} characters, which does not fit.");
            var text = decodeText ? ReadName(reader, position, length, capture) : "";
            position += length;
            return text;
        }
        position += 2;
        var remaining = c1 - 1;
        if (!BigEndian.IsRangeWithin(position, remaining, reader.Length))
            throw new InvalidDataException($"OMT string declares {c1} characters, which does not fit.");
        var shortText = decodeText ? ReadName(reader, position - 1, c1, capture) : "";
        position += remaining;
        return shortText;
    }

    /// <summary>Preserves legacy name decoding and applies strict text budgets only for opted-in source reads.</summary>
    private static string ReadName(BorrowedBinaryReader reader, int offset, int length,
        OmtDirectorySourceCapture? capture) => capture is null
        ? reader.ReadLatin1(offset, length) : capture.ReadName(reader, offset, length);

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
