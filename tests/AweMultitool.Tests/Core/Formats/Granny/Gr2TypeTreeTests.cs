using System.Buffers.Binary;
using AweMultitool.Core.Formats.Granny;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class Gr2TypeTreeTests
{
    [Fact]
    public void ParsesPackedLayoutsAndLazilyReadsEveryObjectReferenceShape()
    {
        var (container, _) = ObjectFixture();

        var expanded = Gr2ExpandedFile.Expand(container);
        var tree = Gr2TypeTree.Parse(expanded);

        Assert.Equal(56, tree.RootType.Size);
        Assert.Equal(
            [0, 4, 8, 16, 24, 32, 40, 52],
            tree.RootType.Members.Select(member => member.ObjectOffset));
        Assert.Equal(42u, tree.RootObject["Count"].ReadUInt32());
        Assert.Equal("Café", tree.RootObject["Title"].ReadString());

        var point = Assert.IsType<Gr2Object>(tree.RootObject["Point"].ReadObject());
        Assert.Equal(1.5f, point["X"].ReadSingle());
        Assert.Equal(5, point["Flags"].ReadUInt16(0));
        Assert.Equal(9, point["Flags"].ReadUInt16(1));

        var direct = tree.RootObject["Items"].ReadObjects();
        Assert.Equal(2, direct.Count);
        Assert.Equal(new Gr2Address(0, 384), direct.ElementType!.Address);
        Assert.Equal(new Gr2Address(0, 512), direct.DataAddress);
        Assert.False(direct.IsPointerArray);
        Assert.Equal(8, direct.StorageByteCount);
        var directBytes = direct.ReadRaw().Span;
        Assert.Equal(7, BinaryPrimitives.ReadInt32LittleEndian(directBytes));
        Assert.Equal(9, BinaryPrimitives.ReadInt32LittleEndian(directBytes[4..]));
        Assert.Equal(7, direct[0]!["Value"].ReadInt32());
        Assert.Equal(9, direct[1]!["Value"].ReadInt32());
        Assert.NotSame(direct[0], direct[0]);

        var references = tree.RootObject["ItemRefs"].ReadObjects();
        Assert.True(references.IsPointerArray);
        Assert.Equal(new Gr2Address(0, 528), references.DataAddress);
        Assert.Throws<InvalidOperationException>(() => references.ReadRaw());
        Assert.Equal(11, references[0]!["Value"].ReadInt32());
        Assert.Equal(13, references[1]!["Value"].ReadInt32());

        var variant = Assert.IsType<Gr2Object>(tree.RootObject["Variant"].ReadObject());
        Assert.Equal(17, variant["Value"].ReadInt32());

        var variants = tree.RootObject["Variants"].ReadObjects();
        Assert.Equal(19, variants[0]!["Value"].ReadInt32());
        Assert.Equal(23, variants[1]!["Value"].ReadInt32());
        Assert.Null(tree.RootObject["Empty"].ReadObject());

        Assert.Equal(new Gr2Address(0, 560),
            expanded.ReadPointer(new Gr2Address(0, 452)));
        Assert.Equal(0xbaadf00du, expanded.ReadUInt32(new Gr2Address(0, 452)));
    }

    [Fact]
    public void PreservesLogicalSectionsAndRejectsUncheckedPointerValuesAndRanges()
    {
        var first = new byte[8];
        Write(first, 0, 0xfeedface);
        Write(first, 4, 1);
        var second = new byte[] { 0x41, 0x00 };
        var container = Container(
            [
                Section(
                    0,
                    first,
                    [new Gr2Relocation(0, new Gr2Address(1, 0))],
                    [new Gr2Marshalling(1, 0, new Gr2Address(1, 0))]),
                Section(1, second, []),
            ],
            new Gr2Address(0, 0),
            new Gr2Address(0, 0));

        var expanded = Gr2ExpandedFile.Expand(container);

        Assert.Equal(2, expanded.Sections.Count);
        Assert.Equal(
            new Gr2Marshalling(1, 0, new Gr2Address(1, 0)),
            Assert.Single(expanded.Sections[0].Marshalling));
        Assert.Equal("A", expanded.ReadString(expanded.ReadPointer(new Gr2Address(0, 0))!.Value));
        Assert.Throws<InvalidDataException>(() => expanded.ReadPointer(new Gr2Address(0, 4)));
        Assert.Throws<InvalidDataException>(() => expanded.Slice(new Gr2Address(0, 7), 2));
        Assert.Throws<InvalidDataException>(() => expanded.Add(new Gr2Address(0, 8), 1));
        Assert.Throws<InvalidDataException>(() => expanded.Add(new Gr2Address(0, 80), -79));
        Assert.False(expanded.TryGetRelocation(new Gr2Address(2, 0), out _));
    }

    [Fact]
    public void EmptyArraysIgnoreTheirStaleUnrelocatedPointerSlots()
    {
        var data = new byte[256];
        WriteMember(data, 0, Gr2MemberType.ReferenceToArray);
        WriteMember(data, 32, Gr2MemberType.ReferenceToVariantArray);
        WriteMember(data, 64, Gr2MemberType.End);
        WriteMember(data, 96, Gr2MemberType.UInt8);
        WriteMember(data, 128, Gr2MemberType.End);
        Write(data, 168, 0x001f782c);
        Write(data, 172, 0x001f1234);
        Write(data, 180, 0x001f5678);
        var container = Container(
            [Section(0, data, [new Gr2Relocation(8, new Gr2Address(0, 96))])],
            new Gr2Address(0, 0),
            new Gr2Address(0, 164));

        var root = Gr2TypeTree.Parse(container).RootObject;
        var direct = root.Members[0].ReadObjects();
        var variant = root.Members[1].ReadObjects();

        Assert.Empty(direct);
        Assert.NotNull(direct.ElementType);
        Assert.Null(direct.DataAddress);
        Assert.Empty(variant);
        Assert.Null(variant.ElementType);
        Assert.Null(variant.DataAddress);
    }

    [Fact]
    public void RecognizesAllFixedMemberIdsAndTheirRuntimeSizes()
    {
        var data = new byte[1_024];
        var expectedSizes = new[]
        {
            4, 8, 8, 8, 8, 12, 4, 68, 4, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 2, 4,
        };
        for (var index = 0; index < expectedSizes.Length; index++)
        {
            WriteMember(data, index * 32, (Gr2MemberType)(index + 2));
            if (index >= 3)
            {
                // +8 is unused for dynamic/scalar kinds and may retain a stale native value.
                Write(data, (index * 32) + 8, 0x1fb030b8);
            }
        }

        WriteMember(data, expectedSizes.Length * 32, Gr2MemberType.End);
        var container = Container(
            [Section(0, data, [])],
            new Gr2Address(0, 0),
            new Gr2Address(0, 800));

        var tree = Gr2TypeTree.Parse(container);

        Assert.Equal(expectedSizes, tree.RootType.Members.Select(member => member.UnitSize));
        Assert.Equal(expectedSizes.Sum(), tree.RootType.Size);
    }

    [Fact]
    public void InlineMemberLayoutIgnoresArrayWidthLikeBothShippedRuntimes()
    {
        var data = new byte[256];
        WriteMember(data, 0, Gr2MemberType.Inline, arrayWidth: 3);
        WriteMember(data, 32, Gr2MemberType.End);
        WriteMember(data, 64, Gr2MemberType.Real32);
        WriteMember(data, 96, Gr2MemberType.End);
        WriteSingle(data, 128, 6.25f);
        var container = Container(
            [Section(0, data, [new Gr2Relocation(8, new Gr2Address(0, 64))])],
            new Gr2Address(0, 0),
            new Gr2Address(0, 128));

        var tree = Gr2TypeTree.Parse(container);
        var inline = Assert.Single(tree.RootType.Members);

        Assert.Equal(3, inline.ArrayWidth);
        Assert.Equal(1, inline.ElementCount);
        Assert.Equal(4, tree.RootType.Size);
        Assert.Equal(6.25f, tree.RootObject.Members[0].ReadObject()!.Members[0].ReadSingle());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            tree.RootObject.Members[0].ReadObject(1));
    }

    [Fact]
    public void RejectsRecursiveInlineSchemasBeforeReadingAnObject()
    {
        var data = new byte[96];
        WriteMember(data, 0, Gr2MemberType.Inline);
        var relocations = new[] { new Gr2Relocation(8, new Gr2Address(0, 0)) };
        var container = Container(
            [Section(0, data, relocations)],
            new Gr2Address(0, 0),
            new Gr2Address(0, 80));

        var error = Assert.Throws<InvalidDataException>(() => Gr2TypeTree.Parse(container));

        Assert.Contains("form a cycle", error.Message);
    }

    [Fact]
    public void RejectsUnterminatedStringsAndNegativeDynamicArrayCounts()
    {
        var (container, bytes) = ObjectFixture();
        bytes[^1] = 0x58;
        var expanded = Gr2ExpandedFile.Expand(container);
        Assert.Throws<InvalidDataException>(() =>
            expanded.ReadString(new Gr2Address(0, bytes.Length - 1)));

        Write(bytes, 464, uint.MaxValue);
        expanded = Gr2ExpandedFile.Expand(container);
        var tree = Gr2TypeTree.Parse(expanded);
        var error = Assert.Throws<InvalidDataException>(() =>
            tree.RootObject["Items"].ReadObjects());
        Assert.Contains("negative count", error.Message);

        Write(bytes, 464, 100);
        tree = Gr2TypeTree.Parse(Gr2ExpandedFile.Expand(container));
        error = Assert.Throws<InvalidDataException>(() =>
            tree.RootObject["Items"].ReadObjects());
        Assert.Contains("out-of-bounds", error.Message);
    }

    private static (Gr2Container Container, byte[] Bytes) ObjectFixture()
    {
        var data = new byte[768];
        var relocations = new List<Gr2Relocation>();
        var nextString = 600;

        Member(0, Gr2MemberType.UInt32, "Count");
        Member(32, Gr2MemberType.String, "Title");
        Member(64, Gr2MemberType.Inline, "Point", referenceType: 288);
        Member(96, Gr2MemberType.ReferenceToArray, "Items", referenceType: 384);
        Member(128, Gr2MemberType.ArrayOfReferences, "ItemRefs", referenceType: 384);
        Member(160, Gr2MemberType.VariantReference, "Variant");
        Member(192, Gr2MemberType.ReferenceToVariantArray, "Variants");
        Member(224, Gr2MemberType.EmptyReference, "Empty");
        WriteMember(data, 256, Gr2MemberType.End);

        Member(288, Gr2MemberType.Real32, "X");
        Member(320, Gr2MemberType.UInt16, "Flags", arrayWidth: 2);
        WriteMember(data, 352, Gr2MemberType.End);

        Member(384, Gr2MemberType.Int32, "Value");
        WriteMember(data, 416, Gr2MemberType.End);

        Write(data, 448, 42);
        Relocate(452, 560);                       // Title
        WriteSingle(data, 456, 1.5f);             // inline Point
        Write(data, 460, 5);
        WriteUInt16(data, 462, 9);
        Write(data, 464, 2);                      // direct Items
        Relocate(468, 512);
        Write(data, 472, 2);                      // ItemRefs pointer table
        Relocate(476, 528);
        Relocate(480, 384);                       // Variant type then object
        Relocate(484, 536);
        Relocate(488, 384);                       // Variant array type, count, data
        Write(data, 492, 2);
        Relocate(496, 540);
        Write(data, 500, 0);                      // EmptyReference

        Write(data, 512, 7);
        Write(data, 516, 9);
        Write(data, 520, 11);
        Write(data, 524, 13);
        Relocate(528, 520);
        Relocate(532, 524);
        Write(data, 536, 17);
        Write(data, 540, 19);
        Write(data, 544, 23);
        new byte[] { 0x43, 0x61, 0x66, 0xe9, 0x00 }.CopyTo(data, 560);

        return (
            Container(
                [Section(0, data, relocations)],
                new Gr2Address(0, 0),
                new Gr2Address(0, 448)),
            data);

        void Member(
            int offset,
            Gr2MemberType type,
            string name,
            int? referenceType = null,
            int arrayWidth = 0)
        {
            WriteMember(data, offset, type, arrayWidth);
            var nameOffset = nextString;
            nextString += WriteAscii(data, nextString, name);
            Relocate(offset + 4, nameOffset);
            if (referenceType is { } target)
            {
                Relocate(offset + 8, target);
            }
        }

        void Relocate(int source, int target)
        {
            Write(data, source, 0xbaadf00d);
            relocations.Add(new Gr2Relocation(source, new Gr2Address(0, target)));
        }
    }

    private static Gr2Container Container(
        IReadOnlyList<Gr2Section> sections,
        Gr2Address rootType,
        Gr2Address rootObject) =>
        new()
        {
            Name = "synthetic.gr2",
            HeaderSize = 0,
            HeaderFormat = 0,
            Version = 6,
            TotalSize = sections.Sum(section => section.DataSize),
            Crc = 0,
            SectionArrayOffset = 0,
            RootTypeDefinition = rootType,
            RootObject = rootObject,
            TypeTag = 0x8000000b,
            ExtraTags = [0u, 0u, 0u, 0u],
            Sections = sections,
        };

    private static Gr2Section Section(
        int index,
        byte[] data,
        IReadOnlyList<Gr2Relocation> relocations,
        IReadOnlyList<Gr2Marshalling>? marshalling = null) =>
        new()
        {
            Index = index,
            Compression = Gr2Compression.None,
            DataOffset = 0,
            DataSize = data.Length,
            ExpandedDataSize = data.Length,
            Alignment = 4,
            First16Bit = data.Length,
            First8Bit = data.Length,
            RelocationsOffset = 0,
            Relocations = relocations,
            MarshallingOffset = 0,
            Marshalling = marshalling ?? [],
            Data = data,
        };

    private static void WriteMember(
        byte[] data, int offset, Gr2MemberType type, int arrayWidth = 0)
    {
        Write(data, offset, (uint)type);
        Write(data, offset + 12, (uint)arrayWidth);
    }

    private static int WriteAscii(byte[] data, int offset, string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            data[offset + index] = checked((byte)text[index]);
        }

        data[offset + text.Length] = 0;
        return text.Length + 1;
    }

    private static void WriteSingle(byte[] data, int offset, float value) =>
        Write(data, offset, BitConverter.SingleToUInt32Bits(value));

    private static void WriteUInt16(byte[] data, int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), value);

    private static void Write(byte[] data, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);
}
