using System.Globalization;
using System.Numerics;
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Gen4;

/// <summary>One <c>key=value</c> pair, the unit both a level object and a <c>.def</c> are made of.</summary>
public sealed record Gen4Property(string Key, string Value);

/// <summary>One entity in a generation-4 level file.</summary>
public sealed class LevelObject
{
    /// <summary>The four-character code, read the way it was authored (it is reversed on disc).</summary>
    public required string Code { get; init; }

    /// <summary>
    /// The full C++ inheritance chain the engine wrote, e.g.
    /// <c>CGAMEOBJECT_C3DOBJECT_C3DANIMATEDOBJECT_C3DEVENTANIMATED_C3DAI</c>. Its prefix, not the
    /// four-character code, is what sizes the class tail.
    /// </summary>
    public required string ClassName { get; init; }

    /// <summary>The instance name, e.g. <c>spongebob</c>.</summary>
    public required string Name { get; init; }

    /// <summary>Where this object begins in the file.</summary>
    public required int Offset { get; init; }

    /// <summary>The bytes of the class tail after the property list.</summary>
    public required int TailLength { get; init; }

    /// <summary>The animation count read from a <c>C3DOBJECT</c> tail, otherwise zero.</summary>
    public int AnimCount { get; init; }

    /// <summary>The properties in the order they were written, duplicates and all.</summary>
    public required IReadOnlyList<Gen4Property> Properties { get; init; }

    /// <summary>
    /// The value of a property, matched without regard to case, resolving duplicates last-wins.
    /// </summary>
    public string? Value(string key)
    {
        for (var i = Properties.Count - 1; i >= 0; i--)
        {
            if (string.Equals(Properties[i].Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return Properties[i].Value;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads the comma-separated <c>POSITION</c> property as the engine's world X/Y/Z vector.
    /// </summary>
    public bool TryGetPosition(out Vector3 position)
    {
        position = default;
        var value = Value("POSITION");
        if (value is null)
        {
            return false;
        }

        var components = value.Split(',', StringSplitOptions.TrimEntries);
        if (components.Length != 3 ||
            !float.TryParse(components[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
            !float.TryParse(components[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) ||
            !float.TryParse(components[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var z) ||
            !float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z))
        {
            return false;
        }

        position = new Vector3(x, y, z);
        return true;
    }
}

/// <summary>
/// A generation-4 level file — the extensionless binary a <c>Levelfile</c> directory holds. It is a
/// header, a flat object stream, a one-byte trailer and a fixed 512×512 walk grid.
/// </summary>
/// <remarks>
/// The file states no lengths, so exact byte consumption is the only integrity check, exactly as in
/// the scene stream. The one thing that makes it walkable is that every object writes its full class
/// name, and the bytes after its property list — the <em>class tail</em> — are sized by that name's
/// prefix: a <c>C2DSPRITE</c> is 240, a <c>C3DPARTICLES</c> is nothing, and a <c>C3DOBJECT</c> is
/// <c>756 + 68·animCount</c> where the count is a word inside the tail. An unseen subclass inherits
/// its parent's tail for free, which is why the inline name beats a compiled-in registry.
/// </remarks>
public sealed class LevelDocument
{
    /// <summary>The one version every level file carries.</summary>
    public const uint FormatVersion = 260;

    /// <summary>The walk grid is a fixed square raster, one byte per cell.</summary>
    public const int WalkGridSide = 512;

    /// <summary>The walk grid's byte length, <c>512 × 512</c>.</summary>
    public const int WalkGridBytes = WalkGridSide * WalkGridSide;

    public required string Name { get; init; }

    public required uint Version { get; init; }

    /// <summary>The eight header floats; the first seven are identical across every level file.</summary>
    public required IReadOnlyList<float> Parameters { get; init; }

    public required IReadOnlyList<LevelObject> Objects { get; init; }

    /// <summary>The 262,144-byte walk grid, or empty when the file stopped short of it.</summary>
    public required byte[] WalkGrid { get; init; }

    public required int Length { get; init; }

    /// <summary>How many bytes the walk accounted for. Equal to <see cref="Length"/> when whole.</summary>
    public required int BytesConsumed { get; init; }

    /// <summary>Whether every byte was accounted for — the only correctness gate the format offers.</summary>
    public bool IsComplete => BytesConsumed == Length;

    /// <summary>Whether the walk grid marks any cell — nine of the sixteen are entirely zero.</summary>
    public bool HasWalkGrid => WalkGrid.Length == WalkGridBytes && Array.Exists(WalkGrid, cell => cell != 0);
}

/// <summary>Reads the generation-4 level files.</summary>
public static class LevelFile
{
    private const int HeaderLength = 40;          // u32 version + f32[8] + u32 objectCount
    private const int CodeSlot = 4;
    private const int ClassNameSlot = 128;
    private const int NameSlot = 32;
    private const int RuntimeWords = 8;           // two u32 the engine writes and we skip
    private const int KeySlot = 32;
    private const int ValueSlot = 97;
    private const int PropertyRecord = KeySlot + ValueSlot;   // 129
    private const int ObjectPrefix = CodeSlot + ClassNameSlot + NameSlot + RuntimeWords + 2;
    private const int TrailerAndGrid = 1 + LevelDocument.WalkGridBytes;

    private const int SpriteTail = 240;
    private const int ObjectTailBase = 756;
    private const int AnimStride = 68;
    private const int AnimCountOffset = 712;      // the u32 count, inside a C3DOBJECT tail

    private const string GameObjectPrefix = "CGAMEOBJECT";
    private const string SpritePrefix = "CGAMEOBJECT_C2DSPRITE";
    private const string ParticlesPrefix = "CGAMEOBJECT_C3DPARTICLES";
    private const string ObjectPrefixName = "CGAMEOBJECT_C3DOBJECT";

    /// <summary>Reads a level file, walking as far as the class tails let it.</summary>
    public static LevelDocument Parse(byte[] data, string name)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Length < HeaderLength + TrailerAndGrid || LittleEndian.U32(data, 0) != LevelDocument.FormatVersion)
        {
            throw new InvalidDataException($"{name}: not a generation-4 level file.");
        }

        var parameters = new float[8];
        for (var i = 0; i < parameters.Length; i++)
        {
            parameters[i] = LittleEndian.F32(data, 4 + (i * 4));
        }

        var objectCount = LittleEndian.U32(data, 36);
        var objects = new List<LevelObject>();
        var position = HeaderLength;

        for (uint i = 0; i < objectCount; i++)
        {
            if (!LittleEndian.IsRangeWithin(position, ObjectPrefix, data.Length))
            {
                break;
            }

            var objectStart = position;
            var code = LittleEndian.TagReversed(data, position);
            var className = Slot(data, position + CodeSlot, ClassNameSlot);
            var objectName = Slot(data, position + CodeSlot + ClassNameSlot, NameSlot);
            var propertyCount = LittleEndian.U16(data, position + CodeSlot + ClassNameSlot + NameSlot + RuntimeWords);
            position += ObjectPrefix;

            if (!LittleEndian.IsRangeWithin(position, (long)propertyCount * PropertyRecord, data.Length))
            {
                position = objectStart;
                break;
            }

            var properties = new List<Gen4Property>(propertyCount);
            for (var p = 0; p < propertyCount; p++)
            {
                var key = Slot(data, position, KeySlot);
                var value = Slot(data, position + KeySlot, ValueSlot);
                properties.Add(new Gen4Property(key, value));
                position += PropertyRecord;
            }

            var (tailLength, animCount) = Tail(className, data, position);
            if (tailLength < 0 || !LittleEndian.IsRangeWithin(position, tailLength, data.Length))
            {
                // An unknown class has no length we can compute, so the walk cannot go on. Keep what
                // was read and let BytesConsumed report where it stopped.
                position = objectStart;
                break;
            }

            objects.Add(new LevelObject
            {
                Code = code,
                ClassName = className,
                Name = objectName,
                Offset = objectStart,
                TailLength = tailLength,
                AnimCount = animCount,
                Properties = properties,
            });
            position += tailLength;
        }

        var grid = Array.Empty<byte>();
        var consumed = position;
        if (objects.Count == objectCount && position == data.Length - TrailerAndGrid && data[position] == 0x01)
        {
            grid = data[(position + 1)..];
            consumed = data.Length;
        }

        return new LevelDocument
        {
            Name = name,
            Version = LevelDocument.FormatVersion,
            Parameters = parameters,
            Objects = objects,
            WalkGrid = grid,
            Length = data.Length,
            BytesConsumed = consumed,
        };
    }

    /// <summary>
    /// Whether a candidate extensionless file is a level file. Rejects, among other things, the
    /// zero-byte detritus files that share the <c>Levelfile</c> directories' neighbourhood.
    /// </summary>
    public static bool IsLevelFile(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        return data.Length > HeaderLength + TrailerAndGrid
            && LittleEndian.U32(data, 0) == LevelDocument.FormatVersion
            && data[data.Length - TrailerAndGrid] == 0x01
            && LittleEndian.U32(data, 36) is >= 1 and <= 4096
            && Slot(data, HeaderLength + CodeSlot, ClassNameSlot).StartsWith(GameObjectPrefix, StringComparison.Ordinal);
    }

    /// <summary>The bytes of the class tail, and the animation count when the tail carries one.</summary>
    private static (int Length, int AnimCount) Tail(string className, byte[] data, int tailStart)
    {
        if (className.StartsWith(SpritePrefix, StringComparison.Ordinal))
        {
            return (SpriteTail, 0);
        }

        if (className.StartsWith(ParticlesPrefix, StringComparison.Ordinal))
        {
            return (0, 0);
        }

        if (className.StartsWith(ObjectPrefixName, StringComparison.Ordinal))
        {
            if (!LittleEndian.IsRangeWithin(tailStart, AnimCountOffset + 4, data.Length))
            {
                return (-1, 0);
            }

            var storedCount = LittleEndian.U32(data, tailStart + AnimCountOffset);
            var tailLength = ObjectTailBase + ((long)AnimStride * storedCount);
            var availableBeforeTrailer = (long)data.Length - TrailerAndGrid - tailStart;
            if (storedCount > int.MaxValue ||
                tailLength > int.MaxValue ||
                tailLength > availableBeforeTrailer)
            {
                return (-1, 0);
            }

            return ((int)tailLength, (int)storedCount);
        }

        return (-1, 0);
    }

    /// <summary>Reads a fixed-width slot as text up to its NUL terminator (the filler is <c>0xCD</c>).</summary>
    private static string Slot(byte[] data, int offset, int width)
    {
        var span = data.AsSpan(offset, width);
        var end = span.IndexOf((byte)0);
        return Windows1252.GetString(end < 0 ? span : span[..end]);
    }
}
