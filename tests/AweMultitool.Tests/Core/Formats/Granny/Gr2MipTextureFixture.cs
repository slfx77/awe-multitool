using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Creates a small reflected Granny texture with real schemas, relocations, and borrowed pixel arrays.</summary>
internal sealed class Gr2MipTextureFixture
{
    private readonly byte[] data;
    private readonly List<Gr2Relocation> relocations = [];
    private int nextString = 1600;

    /// <summary>Allocates one bounded section for the schema, objects, and supplied pixel payloads.</summary>
    private Gr2MipTextureFixture(int payloadLength) => data = new byte[4096 + payloadLength];

    /// <summary>Builds the reader-facing first-image mip array without bypassing reflection or pixel-member lookup.</summary>
    internal static Gr2Object Create(int encoding, int width, int height, IReadOnlyList<byte[]> levels,
        bool usePixelBytes = false, int? lastStride = null) =>
        new Gr2MipTextureFixture(levels.Sum(level => level.Length)).Build(encoding, width, height, levels,
            usePixelBytes, lastStride);

    /// <summary>Writes the actual reflected texture records and parses them through the existing Granny reader.</summary>
    private Gr2Object Build(int encoding, int width, int height, IReadOnlyList<byte[]> levels,
        bool usePixelBytes, int? lastStride)
    {
        Member(0, Gr2MemberType.String, "FromFileName");
        Member(32, Gr2MemberType.Int32, "Width");
        Member(64, Gr2MemberType.Int32, "Height");
        Member(96, Gr2MemberType.Int32, "Encoding");
        Member(128, Gr2MemberType.Int32, "SubFormat");
        Member(160, Gr2MemberType.Reference, "Layout", 320);
        Member(192, Gr2MemberType.ReferenceToArray, "Images", 480);
        Member(320, Gr2MemberType.Int32, "BytesPerPixel");
        Member(352, Gr2MemberType.Int32, "ShiftForComponent", arrayWidth: 4);
        Member(384, Gr2MemberType.Int32, "BitsForComponent", arrayWidth: 4);
        Member(480, Gr2MemberType.ReferenceToArray, "MIPLevels", 560);
        Member(560, Gr2MemberType.Int32, "Stride");
        Member(592, Gr2MemberType.ReferenceToArray, usePixelBytes ? "PixelBytes" : "Pixels", 688);
        Member(688, Gr2MemberType.UInt8, "Value");

        Relocate(1024, String("authored.tga"));
        Write(1028, width);
        Write(1032, height);
        Write(1036, encoding);
        Write(1040, 2); // DXT3, when compressed.
        Relocate(1044, 1088);
        Write(1048, 1);
        Relocate(1052, 1152);
        Write(1088, 4);
        for (var component = 0; component < 4; component++)
        {
            Write(1092 + component * 4, component * 8);
            Write(1108 + component * 4, 8);
        }
        Write(1152, levels.Count);
        if (levels.Count > 0) Relocate(1156, 1200);
        var pixelOffset = 2400;
        for (var level = 0; level < levels.Count; level++)
        {
            var mip = 1200 + level * 12;
            Write(mip, level == levels.Count - 1 && lastStride is { } stride ? stride : width * 4);
            Write(mip + 4, levels[level].Length);
            if (levels[level].Length > 0) Relocate(mip + 8, pixelOffset);
            levels[level].CopyTo(data, pixelOffset);
            pixelOffset += levels[level].Length;
            width = Math.Max(width / 2, 1);
        }
        var section = new Gr2Section
        {
            Index = 0, Compression = Gr2Compression.None, DataOffset = 0,
            DataSize = data.Length, ExpandedDataSize = data.Length, Alignment = 4,
            First16Bit = data.Length, First8Bit = data.Length,
            RelocationsOffset = 0, Relocations = relocations, MarshallingOffset = 0,
            Marshalling = [], Data = data
        };
        var container = new Gr2Container
        {
            Name = "authored-mips.gr2", HeaderSize = 0, HeaderFormat = 0, Version = 6,
            TotalSize = data.Length, Crc = 0, SectionArrayOffset = 0,
            RootTypeDefinition = new Gr2Address(0, 0), RootObject = new Gr2Address(0, 1024),
            TypeTag = 0x8000000b, ExtraTags = [0u, 0u, 0u, 0u], Sections = [section]
        };
        return Gr2TypeTree.Parse(container).RootObject;
    }

    /// <summary>Writes a scalar or pointer placeholder in the little-endian section.</summary>
    private void Write(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset), value);

    /// <summary>Stores a null-terminated authored string and returns its section address.</summary>
    private int String(string value)
    {
        var offset = nextString;
        nextString += Encoding.ASCII.GetBytes(value, data.AsSpan(nextString)) + 1;
        return offset;
    }

    /// <summary>Creates a checked relocation rather than writing a process pointer.</summary>
    private void Relocate(int offset, int target)
    {
        Write(offset, unchecked((int)0xbaadf00d));
        relocations.Add(new Gr2Relocation(offset, new Gr2Address(0, target)));
    }

    /// <summary>Writes one canonical 32-byte reflected member declaration.</summary>
    private void Member(int offset, Gr2MemberType type, string name, int? referencedType = null, int arrayWidth = 0)
    {
        Write(offset, (int)type);
        Relocate(offset + 4, String(name));
        if (referencedType is { } target) Relocate(offset + 8, target);
        Write(offset + 12, arrayWidth);
    }

    /// <summary>Creates a constant RGBA image whose authored mip color cannot be synthesized from its parent.</summary>
    internal static byte[] Raw(int width, int height, byte red, byte green, byte blue, byte alpha = 255)
    {
        var bytes = new byte[width * height * 4];
        for (var pixel = 0; pixel < bytes.Length; pixel += 4)
        {
            bytes[pixel] = red;
            bytes[pixel + 1] = green;
            bytes[pixel + 2] = blue;
            bytes[pixel + 3] = alpha;
        }
        return bytes;
    }

    /// <summary>Creates opaque DXT3 blocks with one RGB565 color, including padded edge blocks.</summary>
    internal static byte[] Dxt3(int width, int height, ushort color)
    {
        var bytes = new byte[((width + 3) / 4) * ((height + 3) / 4) * 16];
        for (var block = 0; block < bytes.Length; block += 16)
        {
            bytes.AsSpan(block, 8).Fill(255);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(block + 8), color);
        }
        return bytes;
    }
}
