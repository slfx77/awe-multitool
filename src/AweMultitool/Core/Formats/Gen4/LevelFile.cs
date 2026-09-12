using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Gen4;

/// <summary>Reads the generation-4 level files.</summary>
public static class LevelFile
{
    private const int HeaderLength = 40; // u32 version + f32[8] + u32 objectCount
    private const int CodeSlot = 4;
    private const int ClassNameSlot = 128;
    private const int NameSlot = 32;
    private const int RuntimeWords = 8; // two u32 the engine writes and we skip
    private const int KeySlot = 32;
    private const int ValueSlot = 97;
    private const int PropertyRecord = KeySlot + ValueSlot; // 129
    private const int ObjectPrefix = CodeSlot + ClassNameSlot + NameSlot + RuntimeWords + 2;
    private const int TrailerAndGrid = 1 + LevelDocument.WalkGridBytes;

    private const int SpriteTail = 240;
    private const int ObjectTailBase = 756;
    private const int AnimStride = 68;
    private const int AnimCountOffset = 712; // the u32 count, inside a C3DOBJECT tail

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
            parameters[i] = LittleEndian.F32(data, 4 + i * 4);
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
                Properties = properties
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
            BytesConsumed = consumed
        };
    }

    /// <summary>
    ///     Whether a candidate extensionless file is a level file. Rejects, among other things, the
    ///     zero-byte detritus files that share the <c>Levelfile</c> directories' neighbourhood.
    /// </summary>
    public static bool IsLevelFile(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        return data.Length > HeaderLength + TrailerAndGrid
               && LittleEndian.U32(data, 0) == LevelDocument.FormatVersion
               && data[data.Length - TrailerAndGrid] == 0x01
               && LittleEndian.U32(data, 36) is >= 1 and <= 4096
               && Slot(data, HeaderLength + CodeSlot, ClassNameSlot)
                   .StartsWith(GameObjectPrefix, StringComparison.Ordinal);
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
            var tailLength = ObjectTailBase + (long)AnimStride * storedCount;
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