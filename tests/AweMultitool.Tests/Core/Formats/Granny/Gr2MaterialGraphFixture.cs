// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Builds bounded reflected material graphs with real schemas, source bytes and relocations.</summary>
internal sealed class Gr2MaterialGraphFixture
{
    private readonly byte[] _data = new byte[131_072];
    private readonly List<Gr2Relocation> _relocations = [];
    private int _nextString = 100_000;

    /// <summary>Gets the parsed root borrowing this fixture's mutable uncompressed section.</summary>
    internal Gr2Object Root { get; private set; } = null!;

    /// <summary>Creates shared maps, a cycle, exact scalar extension data and an intentionally untraversable texture image array.</summary>
    /// <returns>A complete material graph whose repeated names do not identify objects.</returns>
    internal static Gr2MaterialGraphFixture Material()
    {
        var fixture = new Gr2MaterialGraphFixture();
        fixture.Member(0, Gr2MemberType.String, "Name");
        fixture.Member(32, Gr2MemberType.ReferenceToArray, "Maps", 256);
        fixture.Member(64, Gr2MemberType.Reference, "Texture", 800);
        fixture.Member(96, Gr2MemberType.VariantReference, "ExtendedData");
        fixture.Member(256, Gr2MemberType.String, "Usage");
        fixture.Member(288, Gr2MemberType.Reference, "Map", 0);
        fixture.Member(512, Gr2MemberType.Int32, "AlphaTestEnable");
        fixture.Member(544, Gr2MemberType.UInt8, "AlphaRef");
        fixture.Member(576, Gr2MemberType.UInt8, "ZWriteEnable");
        fixture.Member(608, Gr2MemberType.Int16, "CullMode");
        fixture.Member(640, Gr2MemberType.Real32, "SignedZero");
        fixture.Member(672, Gr2MemberType.Real32, "NotANumber");
        fixture.Member(704, Gr2MemberType.String, "NullLabel");
        fixture.Member(800, Gr2MemberType.String, "FromFileName");
        fixture.Member(832, Gr2MemberType.Int32, "Width");
        fixture.Member(864, Gr2MemberType.Int32, "Height");
        fixture.Member(896, Gr2MemberType.Int32, "Encoding");
        fixture.Member(928, Gr2MemberType.ReferenceToArray, "Images", 1536);
        fixture.Member(1536, Gr2MemberType.UInt8, "Byte");

        var name = fixture.String("same material");
        fixture.Relocate(1024, name);
        fixture.Write(1028, 2);
        fixture.Relocate(1032, 2048);
        fixture.Relocate(1036, 1200);
        fixture.Relocate(1040, 512);
        fixture.Relocate(1044, 1152);
        fixture.Relocate(1088, name);
        fixture.Write(1092, 1);
        fixture.Relocate(1096, 2064);
        fixture.Relocate(1100, 1200);
        fixture.Write(1152, 1);
        fixture._data[1156] = 128;
        fixture._data[1157] = 0;
        BinaryPrimitives.WriteInt16LittleEndian(fixture._data.AsSpan(1158), -2);
        fixture.Write(1160, int.MinValue);
        fixture.Write(1164, 0x7fc12345);
        fixture.Relocate(1200, fixture.String("unreadable-texture.tga"));
        fixture.Write(1204, 256);
        fixture.Write(1208, 256);
        fixture.Write(1212, 99);
        fixture.Write(1216, int.MaxValue);
        fixture.Relocate(2048, fixture.String("Diffuse Color"));
        fixture.Relocate(2052, 1088);
        fixture.Relocate(2056, fixture.String("Opacity"));
        fixture.Relocate(2060, 1088);
        fixture.Relocate(2064, fixture.String("Back reference"));
        fixture.Relocate(2068, 1024);
        return fixture.Parse();
    }

    /// <summary>Creates two typed views of the same source address to detect address-only deduplication.</summary>
    /// <returns>A root with signed and unsigned interpretations retained as separate objects.</returns>
    internal static Gr2MaterialGraphFixture TypeAliases()
    {
        var fixture = new Gr2MaterialGraphFixture();
        fixture.Member(0, Gr2MemberType.VariantReference, "Texture");
        fixture.Member(32, Gr2MemberType.VariantReference, "Unsigned");
        fixture.Member(256, Gr2MemberType.Int32, "Value");
        fixture.Member(512, Gr2MemberType.UInt32, "Value");
        fixture.Relocate(1024, 256);
        fixture.Relocate(1028, 1088);
        fixture.Relocate(1032, 512);
        fixture.Relocate(1036, 1088);
        fixture.Write(1088, -1);
        return fixture.Parse();
    }

    /// <summary>Creates a nonrecursive-schema chain of distinct reference objects.</summary>
    /// <param name="count">Number of original objects, including the root.</param>
    /// <returns>A chain suitable for exercising the graph's object budget.</returns>
    internal static Gr2MaterialGraphFixture Chain(int count)
    {
        var fixture = new Gr2MaterialGraphFixture();
        fixture.Member(0, Gr2MemberType.Reference, "Next", 0);
        for (var index = 0; index < count - 1; index++)
            fixture.Relocate(1024 + index * 4, 1028 + index * 4);
        return fixture.Parse();
    }

    /// <summary>Creates many scalar values or many null reference occurrences without requiring many target objects.</summary>
    /// <param name="count">The requested number of retained occurrences.</param>
    /// <param name="references">Whether occurrences are array reference slots rather than fixed-width scalar values.</param>
    /// <returns>A root exercising the aggregate member/value budget.</returns>
    internal static Gr2MaterialGraphFixture Values(int count, bool references)
    {
        var fixture = new Gr2MaterialGraphFixture();
        if (references)
        {
            fixture.Member(0, Gr2MemberType.ArrayOfReferences, "References", 256);
            fixture.Member(256, Gr2MemberType.Int32, "Value");
            fixture.Write(1024, count);
            fixture.Relocate(1028, 2048);
        }
        else
        {
            fixture.Member(0, Gr2MemberType.UInt8, "Values", arrayWidth: count);
        }
        return fixture.Parse();
    }

    /// <summary>Creates one oversized ASCII source value without allocating a proportional graph.</summary>
    /// <param name="length">The number of ASCII payload bytes, excluding its terminator.</param>
    /// <returns>A root exercising aggregate retained-string admission.</returns>
    internal static Gr2MaterialGraphFixture LongString(int length)
    {
        var fixture = new Gr2MaterialGraphFixture();
        fixture.Member(0, Gr2MemberType.String, "Name");
        fixture._nextString = 2048;
        fixture.Relocate(1024, fixture.String(new string('x', length)));
        return fixture.Parse();
    }

    /// <summary>Mutates the borrowed original extension after a graph snapshot has been returned.</summary>
    /// <param name="value">Replacement signed AlphaTestEnable bits.</param>
    internal void ChangeAlphaTest(int value) => Write(1152, value);

    /// <summary>Parses the original uncompressed section without cloning it or bypassing pointer validation.</summary>
    /// <returns>This fixture with a real reader-owned type tree and a borrowed root.</returns>
    private Gr2MaterialGraphFixture Parse()
    {
        var section = new Gr2Section
        {
            Index = 0,
            Compression = Gr2Compression.None,
            DataOffset = 0,
            DataSize = _data.Length,
            ExpandedDataSize = _data.Length,
            Alignment = 4,
            First16Bit = _data.Length,
            First8Bit = _data.Length,
            RelocationsOffset = 0,
            Relocations = _relocations,
            MarshallingOffset = 0,
            Marshalling = [],
            Data = _data
        };
        Root = Gr2TypeTree.Parse(new Gr2Container
        {
            Name = "material-graph.gr2",
            HeaderSize = 0,
            HeaderFormat = 0,
            Version = 6,
            TotalSize = _data.Length,
            Crc = 0,
            SectionArrayOffset = 0,
            RootTypeDefinition = new Gr2Address(0, 0),
            RootObject = new Gr2Address(0, 1024),
            TypeTag = 0x8000000b,
            ExtraTags = [0u, 0u, 0u, 0u],
            Sections = [section]
        }).RootObject;
        return this;
    }

    /// <summary>Stores one little-endian signed word while preserving its exact source bits.</summary>
    /// <param name="offset">Section-relative destination.</param><param name="value">The stored word.</param>
    private void Write(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(_data.AsSpan(offset), value);

    /// <summary>Appends a null-terminated ASCII value and returns its original section offset.</summary>
    /// <param name="value">The source string to retain.</param><returns>The string's original byte address.</returns>
    private int String(string value)
    {
        var offset = _nextString;
        _nextString += Encoding.ASCII.GetBytes(value, _data.AsSpan(_nextString)) + 1;
        return offset;
    }

    /// <summary>Creates a source relocation instead of embedding an unchecked process pointer.</summary>
    /// <param name="offset">The original pointer slot.</param><param name="target">Its section-relative target.</param>
    private void Relocate(int offset, int target)
    {
        Write(offset, unchecked((int)0xbaadf00d));
        _relocations.Add(new Gr2Relocation(offset, new Gr2Address(0, target)));
    }

    /// <summary>Writes one canonical type member with an optional referenced schema and fixed element width.</summary>
    /// <param name="offset">Original type-member address.</param><param name="type">The source member kind.</param>
    /// <param name="name">The authored member name.</param><param name="referencedType">Optional static target schema.</param>
    /// <param name="arrayWidth">Zero for one element, otherwise the explicit fixed width.</param>
    private void Member(int offset, Gr2MemberType type, string name, int? referencedType = null, int arrayWidth = 0)
    {
        Write(offset, (int)type);
        Relocate(offset + 4, String(name));
        if (referencedType is { } target) Relocate(offset + 8, target);
        Write(offset + 12, arrayWidth);
    }
}
