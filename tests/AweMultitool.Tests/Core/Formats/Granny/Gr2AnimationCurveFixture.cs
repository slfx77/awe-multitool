using System.Buffers.Binary;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Prepares tiny synthetic raw-float Granny 2 curves without imported game bytes.</summary>
internal static class Gr2AnimationCurveFixture
{
    /// <summary>Parses one raw-float curve through the production reflected schema reader.</summary>
    internal static Gr2AnimationCurve ReadCurve(
        int degree,
        float[] knots,
        float[] controls,
        int dimension,
        string? semanticPath = null,
        string sourceName = "curve.gr2")
    {
        return Gr2AnimationCurve.Read(
            CurveObject(degree, knots, controls, sourceName: sourceName),
            dimension,
            semanticPath);
    }

    /// <summary>Builds independent reflected curve bytes with optional malformed schema and relocation fields.</summary>
    internal static Gr2Object CurveObject(
        int degree,
        float[] knots,
        float[] controls,
        string controlsName = "Controls",
        Gr2MemberType arrayElementType = Gr2MemberType.Real32,
        bool relocateControls = true,
        bool relocateKnots = true,
        string sourceName = "curve.gr2")
    {
        const int curveType = 0;
        const int scalarType = 128;
        const int rootObject = 256;
        const int knotData = 320;
        const int controlData = 512;
        var data = new byte[1024];
        var relocations = new List<Gr2Relocation>();
        var nextString = 192;

        WriteMember(0, Gr2MemberType.Int32, "Degree");
        WriteMember(32, Gr2MemberType.ReferenceToArray, "Knots", scalarType);
        WriteMember(64, Gr2MemberType.ReferenceToArray, controlsName, scalarType);
        WriteMemberRecord(data, 96, Gr2MemberType.End);

        WriteMember(128, arrayElementType, "Real32");
        WriteMemberRecord(data, 160, Gr2MemberType.End);

        Write(data, rootObject, unchecked((uint)degree));
        Write(data, rootObject + 4, (uint)knots.Length);
        if (knots.Length > 0 && relocateKnots)
        {
            Relocate(rootObject + 8, knotData);
        }

        Write(data, rootObject + 12, (uint)controls.Length);
        if (controls.Length > 0 && relocateControls)
        {
            Relocate(rootObject + 16, controlData);
        }

        for (var index = 0; index < knots.Length; index++)
        {
            WriteSingle(data, knotData + index * sizeof(float), knots[index]);
        }

        for (var index = 0; index < controls.Length; index++)
        {
            WriteSingle(data, controlData + index * sizeof(float), controls[index]);
        }

        var container = new Gr2Container
        {
            Name = sourceName,
            HeaderSize = 0,
            HeaderFormat = 0,
            Version = 6,
            TotalSize = data.Length,
            Crc = 0,
            SectionArrayOffset = 0,
            RootTypeDefinition = new Gr2Address(0, curveType),
            RootObject = new Gr2Address(0, rootObject),
            TypeTag = 0x8000000b,
            ExtraTags = [0u, 0u, 0u, 0u],
            Sections =
            [
                new Gr2Section
                {
                    Index = 0,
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
                    Marshalling = [],
                    Data = data
                }
            ]
        };
        return Gr2TypeTree.Parse(container).RootObject;

        /// <summary>Writes one reflected member and its relocated name and optional element schema.</summary>
        void WriteMember(
            int offset, Gr2MemberType type, string name, int? referenceType = null)
        {
            WriteMemberRecord(data, offset, type);
            var nameOffset = nextString;
            nextString += WriteAscii(data, nextString, name);
            Relocate(offset + 4, nameOffset);
            if (referenceType is { } target)
            {
                Relocate(offset + 8, target);
            }
        }

        /// <summary>Adds a section-local reference with an intentionally unusable raw pointer.</summary>
        void Relocate(int source, int target)
        {
            Write(data, source, 0xbaadf00d);
            relocations.Add(new Gr2Relocation(source, new Gr2Address(0, target)));
        }
    }

    /// <summary>Writes a reflected member opcode and scalar width in little-endian order.</summary>
    private static void WriteMemberRecord(
        byte[] data, int offset, Gr2MemberType type, int arrayWidth = 0)
    {
        Write(data, offset, (uint)type);
        Write(data, offset + 12, (uint)arrayWidth);
    }

    /// <summary>Writes one null-terminated ASCII fixture string and returns the consumed byte count.</summary>
    private static int WriteAscii(byte[] data, int offset, string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            data[offset + index] = checked((byte)text[index]);
        }

        data[offset + text.Length] = 0;
        return text.Length + 1;
    }

    /// <summary>Preserves one authored float bit pattern in the independent binary fixture.</summary>
    private static void WriteSingle(byte[] data, int offset, float value)
    {
        Write(data, offset, BitConverter.SingleToUInt32Bits(value));
    }

    /// <summary>Writes one little-endian unsigned field at a known fixture offset.</summary>
    private static void Write(byte[] data, int offset, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);
    }
}
