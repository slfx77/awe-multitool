using System.Buffers.Binary;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class Gr2ContainerTests
{
    [Fact]
    public void ParsesSectionsRelocationsAndSixteenByteMarshallingRecords()
    {
        var data = Fixture();

        var container = Gr2Container.Parse(data, "fixture.gr2");

        Assert.Equal(0xb0, container.HeaderSize);
        Assert.Equal(data.Length, container.TotalSize);
        Assert.Equal(0x58, container.SectionArrayOffset);
        Assert.Equal(new Gr2Address(0, 0), container.RootTypeDefinition);
        Assert.Equal(new Gr2Address(0, 4), container.RootObject);
        Assert.Equal(0x8000000bu, container.TypeTag);
        Assert.Equal([0u, 0u, 0u, 0u], container.ExtraTags);
        Assert.Equal(2, container.Sections.Count);

        var compressed = container.Sections[0];
        Assert.Equal(Gr2Compression.Oodle0, compressed.Compression);
        Assert.Equal(32, compressed.Alignment); // expanded alignment; stored offset 0xcc is unaligned
        Assert.Equal(4, compressed.DataSize);
        Assert.Equal(8, compressed.ExpandedDataSize);
        Assert.Equal([0xaa, 0xbb, 0xcc, 0xdd], compressed.Data.ToArray());
        Assert.Equal(
            new Gr2Relocation(0, new Gr2Address(1, 0)), Assert.Single(compressed.Relocations));
        Assert.Equal(
            new Gr2Marshalling(1, 4, new Gr2Address(1, 0)), Assert.Single(compressed.Marshalling));

        var uncompressed = container.Sections[1];
        Assert.Equal(Gr2Compression.None, uncompressed.Compression);
        Assert.Equal([0x11, 0x22, 0x33, 0x44], uncompressed.Data.ToArray());
        Assert.Empty(uncompressed.Relocations);
        Assert.Empty(uncompressed.Marshalling);
    }

    [Fact]
    public void StrictTilingRejectsAGapEvenWhenEveryRangeIsInBounds()
    {
        var data = Fixture();
        Array.Resize(ref data, data.Length + 1);
        Array.Copy(data, 0xd0, data, 0xd1, 4);
        Write(data, 0x24, (uint)data.Length);
        Write(data, 0x84 + 4, 0xd1);
        Write(data, 0x84 + 28, 0xd1);
        Write(data, 0x84 + 36, 0xd1);

        var error = Assert.Throws<InvalidDataException>(() => Gr2Container.Parse(data, "gap.gr2"));

        Assert.Contains("leaves a gap", error.Message);
    }

    [Fact]
    public void StrictTilingRejectsAnOverlapEvenWhenEveryRangeIsInBounds()
    {
        var data = Fixture();
        Write(data, 0x84 + 4, 0xcf);
        Write(data, 0x84 + 28, 0xcf);
        Write(data, 0x84 + 36, 0xcf);

        var error = Assert.Throws<InvalidDataException>(() => Gr2Container.Parse(data, "overlap.gr2"));

        Assert.Contains("overlaps the previous range", error.Message);
    }

    [Fact]
    public void ValidatesAllSectionOffsetsBeforeReadingTheFirstRelocation()
    {
        var data = Fixture();
        Write(data, 0xb0 + 4, 2);      // Invalid target in the first section's relocation payload.
        Write(data, 0x84 + 28, 0xb0);  // The second section repeats the first relocation offset.

        var error = Assert.Throws<InvalidDataException>(() => Gr2Container.Parse(data, "fixture.gr2"));

        Assert.Contains("section 1 relocation table", error.Message);
        Assert.Contains("overlaps", error.Message);
    }

    [Fact]
    public void RejectsAnOutOfRangeRelocationBeforeACodecCanSeeIt()
    {
        var data = Fixture();
        Write(data, 0xb0 + 4, 2); // section indices are 0 and 1

        var error = Assert.Throws<InvalidDataException>(() => Gr2Container.Parse(data, "reloc.gr2"));

        Assert.Contains("targets section 2", error.Message);
    }

    [Theory]
    [InlineData(0xb0, 2u)] // source slot is not four-byte aligned
    [InlineData(0xb0, 8u)] // four-byte source slot ends outside the expanded section
    [InlineData(0xb8, 4u)] // target offset equals the target section's expanded size
    public void RejectsInvalidRelocationOffsetsBeforeACodecCanSeeThem(int offset, uint value)
    {
        var data = Fixture();
        Write(data, offset, value);

        var error = Assert.Throws<InvalidDataException>(() => Gr2Container.Parse(data, "reloc.gr2"));

        Assert.Contains("out-of-bounds relocation", error.Message);
    }

    [Fact]
    public void RejectsAnUncompressedSizeMismatch()
    {
        var data = Fixture();
        Write(data, 0x84 + 12, 5);

        var error = Assert.Throws<InvalidDataException>(() => Gr2Container.Parse(data, "size.gr2"));

        Assert.Contains("uncompressed section 1", error.Message);
    }

    [Fact]
    public void RejectsASectionTableThatDoesNotEndAtHeaderSize()
    {
        var data = Fixture();
        Write(data, 0x10, 0xaf);

        var error = Assert.Throws<InvalidDataException>(() => Gr2Container.Parse(data, "header.gr2"));

        Assert.Contains("section table does not end exactly", error.Message);
    }

    private static byte[] Fixture()
    {
        var data = new byte[0xd4];
        byte[] magic =
        [
            0xb8, 0x67, 0xb0, 0xca, 0xf8, 0x6d, 0xb1, 0x0f,
            0x84, 0x72, 0x8c, 0x7e, 0x5e, 0x19, 0x00, 0x1e
        ];
        magic.CopyTo(data, 0);
        Write(data, 0x10, 0xb0); // header size
        Write(data, 0x20, 6); // file-info version
        Write(data, 0x24, (uint)data.Length); // total size
        Write(data, 0x28, 0x12345678); // CRC
        Write(data, 0x2c, 0x38); // section table relative to file info
        Write(data, 0x30, 2); // section count
        Write(data, 0x34, 0); // root type section/offset
        Write(data, 0x38, 0);
        Write(data, 0x3c, 0); // root object section/offset
        Write(data, 0x40, 4);
        Write(data, 0x44, 0x8000000b); // type tag

        Section(data, 0x58,
            1, 0xcc, 4, 8,
            32, 4, 8,
            0xb0, 1,
            0xbc, 1);
        Section(data, 0x84,
            0, 0xd0, 4, 4,
            4, 0, 0,
            0xd0, 0,
            0xd0, 0);

        Write(data, 0xb0, 0); // relocation: source offset, target section, target offset
        Write(data, 0xb4, 1);
        Write(data, 0xb8, 0);
        Write(data, 0xbc, 1); // marshalling: count, offset, type section, type offset
        Write(data, 0xc0, 4);
        Write(data, 0xc4, 1);
        Write(data, 0xc8, 0);
        data[0xcc] = 0xaa;
        data[0xcd] = 0xbb;
        data[0xce] = 0xcc;
        data[0xcf] = 0xdd;
        data[0xd0] = 0x11;
        data[0xd1] = 0x22;
        data[0xd2] = 0x33;
        data[0xd3] = 0x44;
        return data;
    }

    private static void Section(
        byte[] data, int offset,
        uint compression, uint dataOffset, uint dataSize, uint expandedSize,
        uint alignment, uint first16Bit, uint first8Bit,
        uint relocationsOffset, uint relocationsCount,
        uint marshallingOffset, uint marshallingCount)
    {
        Write(data, offset, compression);
        Write(data, offset + 4, dataOffset);
        Write(data, offset + 8, dataSize);
        Write(data, offset + 12, expandedSize);
        Write(data, offset + 16, alignment);
        Write(data, offset + 20, first16Bit);
        Write(data, offset + 24, first8Bit);
        Write(data, offset + 28, relocationsOffset);
        Write(data, offset + 32, relocationsCount);
        Write(data, offset + 36, marshallingOffset);
        Write(data, offset + 40, marshallingCount);
    }

    private static void Write(byte[] data, int offset, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);
    }
}
