using System.Numerics;
using System.Text;
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Level;

/// <summary>
/// The complete <c>.gam</c> value-type space. The engine's codec (<c>read_class</c> at
/// <c>0x473b30</c>) dispatches 0–6 through seven-entry jump tables and rejects everything above,
/// naming the codes in its error strings; the shipped data uses five of the seven.
/// </summary>
public enum GamValueKind
{
    /// <summary><c>EDIT_NONE</c>: no payload, size must be 0. Never written by the editor.</summary>
    None = 0,

    /// <summary>
    /// <c>EDIT_ALPHA</c>: length-prefixed text, a count byte followed by that many characters.
    /// </summary>
    Text = 1,

    /// <summary>
    /// <c>EDIT_BOOL</c>. Only <c>RotateToDest</c> uses this, once per object. The last byte is the
    /// boolean; the leading three are struct spill the editor wrote from around an unaligned byte
    /// member, which is why the raw values look like packed flags.
    /// </summary>
    Flags = 2,

    /// <summary><c>EDIT_FLOAT</c>: big-endian IEEE-754 single.</summary>
    Real = 3,

    /// <summary>
    /// <c>EDIT_SPECIFIC</c>. Only <c>LightType</c> uses this, four times in the whole game; on the
    /// wire it is identical to <see cref="Word"/>.
    /// </summary>
    Enumeration = 4,

    /// <summary>
    /// Payload-free like <see cref="None"/> — the engine's writer shares one body between them —
    /// but unnamed: no string for it exists in the binary, and nothing ever registers it.
    /// </summary>
    Reserved = 5,

    /// <summary>
    /// <c>EDIT_LONG</c>: a big-endian 32-bit word. Carries integers, booleans and four-character
    /// codes alike — <c>ObjectID</c> holds <c>'3TRE'</c> where <c>SpriteIndex</c> holds a chunk
    /// number.
    /// </summary>
    Word = 6,
}

/// <summary>One name/value pair inside a <see cref="GamObject"/>.</summary>
public sealed class GamProperty
{
    public required string Name { get; init; }

    public required GamValueKind Kind { get; init; }

    /// <summary>Raw payload, excluding the string length prefix.</summary>
    public required byte[] Raw { get; init; }

    /// <summary>Decoded text for <see cref="GamValueKind.Text"/>, otherwise <see langword="null"/>.</summary>
    public string? Text { get; init; }

    public float? Real => Kind == GamValueKind.Real && Raw.Length >= 4 ? BigEndian.F32(Raw, 0) : null;

    public int? Word =>
        Kind is GamValueKind.Word or GamValueKind.Enumeration && Raw.Length >= 4
            ? BigEndian.I32(Raw, 0)
            : null;

    /// <summary>
    /// Whether a word looks like a four-character code rather than a number.
    /// </summary>
    /// <remarks>
    /// The format does not distinguish them, so this is a heuristic: four printable ASCII bytes.
    /// It is right for <c>ObjectID</c> and for the small integers everything else stores, since a
    /// value in the printable range would have to exceed 500 million to be confused.
    /// </remarks>
    public bool IsCode => Kind is GamValueKind.Word or GamValueKind.Enumeration && IsFourCharacterCode(Raw);

    /// <summary>A printable rendering of the value, used by the CLI and by JSON export.</summary>
    public string Display()
    {
        switch (Kind)
        {
            case GamValueKind.Text:
                return Text ?? "";
            case GamValueKind.Real:
                return (Real ?? 0f).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            case GamValueKind.Word or GamValueKind.Enumeration:
                return IsCode
                    ? $"'{Encoding.Latin1.GetString(Raw)}'"
                    : (Word ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
            default:
                return "0x" + Convert.ToHexString(Raw);
        }
    }

    private static bool IsFourCharacterCode(byte[] raw) =>
        raw.Length == 4 && Array.TrueForAll(raw, b => b is >= 0x20 and < 0x7F);
}

/// <summary>One placed entity: a four-character class code plus its designer-set properties.</summary>
public sealed class GamObject
{
    private readonly Dictionary<string, GamProperty> _byName;

    internal GamObject(
        string classCode, IReadOnlyList<GamProperty> properties, uint checksum, bool checksumValid)
    {
        ClassCode = classCode;
        Properties = properties;
        Checksum = checksum;
        IsChecksumValid = checksumValid;

        _byName = new Dictionary<string, GamProperty>(properties.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var property in properties)
        {
            // Duplicates are not expected, but a repeat must not throw: first occurrence wins.
            _byName.TryAdd(property.Name, property);
        }
    }

    /// <summary>Engine class, e.g. <c>3TRE</c> for a tree or <c>3PIC</c> for a pickup.</summary>
    public string ClassCode { get; }

    public IReadOnlyList<GamProperty> Properties { get; }

    /// <summary>
    /// The word closing every object record: a 32-bit wrapping sum of the raw big-endian value of
    /// every <see cref="GamValueKind.Flags"/>, <see cref="GamValueKind.Real"/>,
    /// <see cref="GamValueKind.Enumeration"/> and <see cref="GamValueKind.Word"/> property. The
    /// engine verifies it on load (<c>0x473e5c</c>) and logs a cheat warning on mismatch.
    /// </summary>
    public uint Checksum { get; }

    /// <summary>Whether <see cref="Checksum"/> matches the recomputed sum. True corpus-wide.</summary>
    public bool IsChecksumValid { get; }

    /// <summary>The designer's name for this instance, e.g. <c>JIM1</c> or <c>C3DTREE</c>.</summary>
    public string Tag => GetText("ObjectTag") ?? ClassCode;

    public Vector3 Position => new(
        GetReal("PositionX") ?? 0f, GetReal("PositionY") ?? 0f, GetReal("PositionZ") ?? 0f);

    /// <summary>Euler rotation in degrees, in the engine's axes.</summary>
    public Vector3 RotationDegrees => new(
        GetReal("RotationX") ?? 0f, GetReal("RotationY") ?? 0f, GetReal("RotationZ") ?? 0f);

    public GamProperty? Get(string name) => _byName.GetValueOrDefault(name);

    public string? GetText(string name) => Get(name)?.Text;

    public float? GetReal(string name) => Get(name)?.Real;

    public int? GetWord(string name) => Get(name)?.Word;
}

/// <summary>A parsed <c>.gam</c> file: every entity placed in one level.</summary>
public sealed class GamLevel
{
    public required string LevelId { get; init; }

    public required IReadOnlyList<GamObject> Objects { get; init; }

    /// <summary>Bytes consumed. Equal to the file length for a well-formed level.</summary>
    public int BytesConsumed { get; init; }
}

/// <summary>
/// Reader for AWE Games' <c>.gam</c> entity files — the layer that places objects in a level.
/// </summary>
/// <remarks>
/// <para>Specification and evidence trail: <c>docs/formats/awe-game-formats.md</c>.</para>
/// <para>
/// Big-endian, like the OMT containers it sits beside, but this is AWE's own format rather than
/// anything in Open Media Toolkit. The four-character magic is the level's own id (<c>LEV1</c>,
/// <c>LV3B</c>, <c>VR07</c>) rather than a constant, so there is nothing to validate it against
/// beyond the structure parsing cleanly to the end of the file.
/// </para>
/// </remarks>
public static class GamFile
{
    /// <summary>
    /// An object with more properties than this is taken as evidence of a desynchronised stream.
    /// The largest real object in the game has 60.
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
    /// What one property adds to the object checksum: its raw big-endian value word for the four
    /// dword-valued types, nothing for text and the two payload-free types — mirroring the
    /// engine's accumulator adds at <c>0x473c4f</c>–<c>0x473cb2</c>.
    /// </summary>
    private static uint Contribution(GamProperty property) =>
        property.Kind is GamValueKind.Flags or GamValueKind.Real
            or GamValueKind.Enumeration or GamValueKind.Word && property.Raw.Length >= 4
            ? BigEndian.U32(property.Raw, 0)
            : 0;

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
