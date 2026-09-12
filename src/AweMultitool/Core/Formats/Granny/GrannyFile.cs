using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>
///     A Granny 1 (<c>.grn</c>) file — the model container of the two oldest post-OMT games. Unlike
///     Granny 2 it carries no compression, so every record reads straight out of the file.
/// </summary>
/// <remarks>
///     The file is a fixed prefix, a header at <c>0x40</c>, three section records, and per section a tag
///     table whose entries tile the section's data pool exactly. The tables are self-terminating and the
///     last entry's offset is the section's byte length, so a completed parse is the integrity check —
///     the offset-addressed equivalent of consuming every byte.
/// </remarks>
public sealed class GrannyFile
{
    /// <summary>The header magic at offset <c>0x40</c>.</summary>
    public const uint Magic = 0xca5e0000u;

    /// <summary>The tag that ends a section's table; its offset is the section size.</summary>
    public const uint Terminator = 0xca5effffu;

    /// <summary>The body section, where the skeleton, mesh, material and animation live.</summary>
    public const uint BodySectionTag = 0xca5e0103u;

    /// <summary>The file-info section, carrying the exporter string and coordinate system.</summary>
    public const uint FileInfoSectionTag = 0xca5e0102u;

    private const int HeaderOffset = 0x40;
    private const int SectionRecordsOffset = 0x60;
    private const int SectionRecordSize = 20;
    private const int TableHeaderSize = 0x10;
    private const int EntrySize = 12;

    public required string Name { get; init; }

    public required IReadOnlyList<GrannySection> Sections { get; init; }

    public GrannySection? Body => Section(BodySectionTag);

    public GrannySection? FileInfo => Section(FileInfoSectionTag);

    public GrannySection? Section(uint tag)
    {
        return Sections.FirstOrDefault(section => section.Tag == tag);
    }

    /// <summary>Whether the bytes carry the Granny 1 header magic.</summary>
    public static bool IsGranny(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.Length >= SectionRecordsOffset && LittleEndian.U32(data, HeaderOffset) == Magic;
    }

    /// <summary>Parses a Granny 1 file into its sections and their record trees.</summary>
    public static GrannyFile Parse(byte[] data, string name)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!IsGranny(data))
        {
            throw new InvalidDataException($"{name}: not a Granny 1 file.");
        }

        var sectionCount = (int)LittleEndian.U32(data, 0x44);
        var sections = new List<GrannySection>(sectionCount);

        for (var s = 0; s < sectionCount; s++)
        {
            var recordOffset = SectionRecordsOffset + s * SectionRecordSize;
            if (!LittleEndian.IsRangeWithin(recordOffset, SectionRecordSize, data.Length))
            {
                throw new InvalidDataException($"{name}: section record {s} runs past the file.");
            }

            var tag = LittleEndian.U32(data, recordOffset);
            var @base = (int)LittleEndian.U32(data, recordOffset + 8);
            sections.Add(ParseSection(data, name, tag, @base));
        }

        return new GrannyFile { Name = name, Sections = sections };
    }

    private static GrannySection ParseSection(byte[] data, string name, uint tag, int @base)
    {
        if (!LittleEndian.IsRangeWithin(@base, TableHeaderSize, data.Length))
        {
            throw new InvalidDataException($"{name}: section {tag:x8} header runs past the file.");
        }

        var entryCount = (int)LittleEndian.U32(data, @base);
        var entries = new (uint Tag, int Offset, int Descendants)[entryCount];
        for (var e = 0; e < entryCount; e++)
        {
            var entryOffset = @base + TableHeaderSize + e * EntrySize;
            if (!LittleEndian.IsRangeWithin(entryOffset, EntrySize, data.Length))
            {
                throw new InvalidDataException($"{name}: section {tag:x8} entry {e} runs past the file.");
            }

            entries[e] = (
                LittleEndian.U32(data, entryOffset),
                (int)LittleEndian.U32(data, entryOffset + 4),
                (int)LittleEndian.U32(data, entryOffset + 8));
        }

        // The last entry is the terminator, and its offset is the section's byte length; every real
        // record's payload runs from its own offset to the next entry's.
        var records = new List<GrannyRecord>(Math.Max(0, entryCount - 1));
        for (var e = 0; e < entryCount - 1; e++)
        {
            var start = @base + entries[e].Offset;
            var end = @base + entries[e + 1].Offset;
            if (start < @base || end < start || end > data.Length)
            {
                throw new InvalidDataException($"{name}: section {tag:x8} record {e} has a bad span.");
            }

            records.Add(new GrannyRecord
            {
                Tag = entries[e].Tag,
                Payload = new ReadOnlyMemory<byte>(data, start, end - start),
                DescendantCount = entries[e].Descendants
            });
        }

        return new GrannySection { Tag = tag, Records = records };
    }
}