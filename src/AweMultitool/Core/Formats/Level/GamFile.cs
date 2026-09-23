using System.Text;
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Level;

/// <summary>
///     Reader for AWE Games' <c>.gam</c> entity files — the layer that places objects in a level.
/// </summary>
/// <remarks>
///     <para>Specification and evidence trail: <c>docs/formats/awe-game-formats.md</c>.</para>
///     <para>
///         Big-endian, like the OMT containers it sits beside, but this is AWE's own format rather than
///         anything in Open Media Toolkit. The four-character magic is the level's own id (<c>LEV1</c>,
///         <c>LV3B</c>, <c>VR07</c>) rather than a constant, so there is nothing to validate it against
///         beyond the structure parsing cleanly to the end of the file.
///     </para>
/// </remarks>
public static class GamFile
{
    /// <summary>
    ///     An object with more properties than this is taken as evidence of a desynchronised stream.
    ///     The largest real object in the game has 60.
    /// </summary>
    private const int MaxPlausibleProperties = 1024;

    public static GamLevel Parse(ReadOnlySpan<byte> data, string name = "level")
    {
        if (data.Length < 8)
        {
            throw new InvalidDataException($"'{name}': {data.Length} bytes is too short to hold a .gam header.");
        }

        var levelId = BigEndian.Tag(data, 0);
        var objectCount = (int)BigEndian.U32(data, 4);
        var p = 8;

        if (objectCount < 0 || (long)objectCount * 12 > data.Length)
        {
            throw new InvalidDataException(
                $"'{name}': declares {objectCount} objects, which cannot fit in {data.Length} bytes.");
        }

        var objects = new GamObject[objectCount];
        for (var i = 0; i < objectCount; i++)
        {
            objects[i] = ReadObject(data, ref p, name, i);
        }

        return new GamLevel { LevelId = levelId, Objects = objects, BytesConsumed = p };
    }

    private static GamObject ReadObject(ReadOnlySpan<byte> data, ref int p, string name, int index)
    {
        Require(p, 8, data.Length, name, $"object {index} header");
        var classCode = BigEndian.Tag(data, p);
        var propertyCount = (int)BigEndian.U32(data, p + 4);
        p += 8;

        if (propertyCount is < 0 or > MaxPlausibleProperties)
        {
            throw new InvalidDataException(
                $"'{name}': object {index} ('{classCode}') declares {propertyCount} properties, " +
                "which means the stream has desynchronised.");
        }

        var properties = new GamProperty[propertyCount];
        uint sum = 0;
        for (var i = 0; i < propertyCount; i++)
        {
            properties[i] = ReadProperty(data, ref p, name, index, i);
            sum += Contribution(properties[i]);
        }

        Require(p, 4, data.Length, name, $"object {index} checksum");
        var checksum = BigEndian.U32(data, p);
        p += 4;

        return new GamObject(classCode, properties, checksum, checksum == sum);
    }

    /// <summary>
    ///     What one property adds to the object checksum: its raw big-endian value word for the four
    ///     dword-valued types, nothing for text and the two payload-free types — mirroring the
    ///     engine's accumulator adds at <c>0x473c4f</c>–<c>0x473cb2</c>.
    /// </summary>
    private static uint Contribution(GamProperty property)
    {
        return property.Kind is GamValueKind.Flags or GamValueKind.Real
            or GamValueKind.Enumeration or GamValueKind.Word && property.Raw.Length >= 4
            ? BigEndian.U32(property.Raw, 0)
            : 0;
    }

    private static GamProperty ReadProperty(
        ReadOnlySpan<byte> data, ref int p, string name, int objectIndex, int propertyIndex)
    {
        Require(p, 1, data.Length, name, $"object {objectIndex} property {propertyIndex} name length");
        int nameLength = data[p];
        p += 1;

        Require(p, nameLength, data.Length, name, $"object {objectIndex} property {propertyIndex} name");
        var propertyName = Encoding.Latin1.GetString(data.Slice(p, nameLength));
        p += nameLength;

        Require(p, 8, data.Length, name, $"property '{propertyName}' header");
        var kind = (GamValueKind)BigEndian.U32(data, p);
        var size = (int)BigEndian.U32(data, p + 4);
        p += 8;

        if (size < 0)
        {
            throw new InvalidDataException($"'{name}': property '{propertyName}' declares a negative size.");
        }

        // The enum is the engine's complete space — its jump tables accept exactly 0-6 and its own
        // default path desynchronises — so a code outside it is corruption, not a gap to skip.
        if (!Enum.IsDefined(kind))
        {
            throw new InvalidDataException(
                $"'{name}': property '{propertyName}' uses unknown value type {(int)kind} " +
                $"({size} bytes) at offset {p - 8}.");
        }

        if (kind == GamValueKind.Text)
        {
            // `size` counts characters; the stored value adds its own count byte in front, and the
            // two agree in every file. Trust the inner byte and validate the pair.
            Require(p, 1, data.Length, name, $"property '{propertyName}' string length");
            int textLength = data[p];
            if (textLength != size)
            {
                throw new InvalidDataException(
                    $"'{name}': property '{propertyName}' declares {size} characters but stores {textLength}.");
            }

            Require(p + 1, textLength, data.Length, name, $"property '{propertyName}' text");
            var text = Encoding.Latin1.GetString(data.Slice(p + 1, textLength));
            var raw = data.Slice(p + 1, textLength).ToArray();
            p += 1 + textLength;

            return new GamProperty { Name = propertyName, Kind = kind, Raw = raw, Text = text };
        }

        Require(p, size, data.Length, name, $"property '{propertyName}' value");
        var value = data.Slice(p, size).ToArray();
        p += size;

        return new GamProperty { Name = propertyName, Kind = kind, Raw = value };
    }

    private static void Require(int offset, int length, int available, string name, string what)
    {
        if (!BigEndian.IsRangeWithin(offset, length, available))
        {
            throw new InvalidDataException(
                $"'{name}': {what} needs {length} bytes at {offset} but the file is {available} bytes.");
        }
    }
}