// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Serializes independently authored parsed fixtures into real original containers for source-reader tests.</summary>
internal static class GrannyModelSourceFixture
{
    /// <summary>Writes complete Granny 1 section tables, offsets, terminators and unchanged payloads.</summary>
    internal static byte[] Encode(GrannyFile file)
    {
        var length = 0x60 + 20 * file.Sections.Count;
        foreach (var section in file.Sections)
            length += 16 + 12 * (section.Records.Count + 1) + section.Records.Sum(record => record.Payload.Length);
        var bytes = new byte[length];
        Write(bytes, 0x40, GrannyFile.Magic);
        Write(bytes, 0x44, (uint)file.Sections.Count);
        var start = 0x60 + 20 * file.Sections.Count;
        for (var sectionIndex = 0; sectionIndex < file.Sections.Count; sectionIndex++)
        {
            var section = file.Sections[sectionIndex];
            Write(bytes, 0x60 + sectionIndex * 20, section.Tag);
            Write(bytes, 0x68 + sectionIndex * 20, (uint)start);
            Write(bytes, start, (uint)(section.Records.Count + 1));
            var payload = 16 + 12 * (section.Records.Count + 1);
            for (var recordIndex = 0; recordIndex < section.Records.Count; recordIndex++)
            {
                var record = section.Records[recordIndex];
                var table = start + 16 + 12 * recordIndex;
                Write(bytes, table, record.Tag);
                Write(bytes, table + 4, (uint)payload);
                Write(bytes, table + 8, (uint)record.DescendantCount);
                record.Payload.Span.CopyTo(bytes.AsSpan(start + payload));
                payload += record.Payload.Length;
            }
            var end = start + 16 + section.Records.Count * 12;
            Write(bytes, end, GrannyFile.Terminator);
            Write(bytes, end + 4, (uint)payload);
            start += payload;
        }
        return bytes;
    }

    /// <summary>Writes a complete revision-six container around unchanged fixture sections and relocation tables.</summary>
    internal static byte[] Encode(Gr2TypeTree tree)
    {
        var source = tree.File.Container;
        var header = 0x58 + source.Sections.Count * 44;
        var length = header + source.Sections.Sum(section => section.Data.Length + 12 * section.Relocations.Count + 16 * section.Marshalling.Count);
        var bytes = new byte[length];
        ReadOnlySpan<byte> magic = [0xb8, 0x67, 0xb0, 0xca, 0xf8, 0x6d, 0xb1, 0x0f,
            0x84, 0x72, 0x8c, 0x7e, 0x5e, 0x19, 0x00, 0x1e];
        magic.CopyTo(bytes);
        Write(bytes, 0x10, (uint)header);
        Write(bytes, 0x20, 6);
        Write(bytes, 0x24, (uint)length);
        Write(bytes, 0x2c, 0x38);
        Write(bytes, 0x30, (uint)source.Sections.Count);
        Write(bytes, 0x34, (uint)source.RootTypeDefinition.Section);
        Write(bytes, 0x38, (uint)source.RootTypeDefinition.Offset);
        Write(bytes, 0x3c, (uint)source.RootObject.Section);
        Write(bytes, 0x40, (uint)source.RootObject.Offset);
        Write(bytes, 0x44, source.TypeTag);
        var offset = header;
        for (var ordinal = 0; ordinal < source.Sections.Count; ordinal++)
        {
            var section = source.Sections[ordinal];
            var table = 0x58 + ordinal * 44;
            Write(bytes, table, (uint)section.Compression);
            Write(bytes, table + 4, (uint)offset);
            Write(bytes, table + 8, (uint)section.Data.Length);
            Write(bytes, table + 12, (uint)section.ExpandedDataSize);
            Write(bytes, table + 16, (uint)section.Alignment);
            Write(bytes, table + 20, (uint)section.First16Bit);
            Write(bytes, table + 24, (uint)section.First8Bit);
            section.Data.Span.CopyTo(bytes.AsSpan(offset));
            offset += section.Data.Length;
            Write(bytes, table + 28, (uint)offset);
            Write(bytes, table + 32, (uint)section.Relocations.Count);
            foreach (var relocation in section.Relocations)
            {
                Write(bytes, offset, (uint)relocation.SourceOffset);
                Write(bytes, offset + 4, (uint)relocation.Target.Section);
                Write(bytes, offset + 8, (uint)relocation.Target.Offset);
                offset += 12;
            }
            Write(bytes, table + 36, (uint)offset);
            Write(bytes, table + 40, (uint)section.Marshalling.Count);
            foreach (var row in section.Marshalling)
            {
                Write(bytes, offset, (uint)row.Count);
                Write(bytes, offset + 4, (uint)row.Offset);
                Write(bytes, offset + 8, (uint)row.Type.Section);
                Write(bytes, offset + 12, (uint)row.Type.Offset);
                offset += 16;
            }
        }
        return bytes;
    }

    /// <summary>Writes one bounded little-endian field into the independent serialized fixture.</summary>
    private static void Write(byte[] bytes, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
}
