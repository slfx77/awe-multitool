using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Core.IO;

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
    private const int GridReadBytes = 4096;

    private const int SpriteTail = 240;
    private const int ObjectTailBase = 756;
    private const int AnimStride = 68;
    private const int AnimCountOffset = 712; // the u32 count, inside a C3DOBJECT tail

    private const string GameObjectPrefix = "CGAMEOBJECT";
    private const string SpritePrefix = "CGAMEOBJECT_C2DSPRITE";
    private const string ParticlesPrefix = "CGAMEOBJECT_C3DPARTICLES";
    private const string ObjectPrefixName = "CGAMEOBJECT_C3DOBJECT";

    /// <summary>Reads a level file, walking as far as the class tails let it.</summary>
    /// <param name="data">The complete original level bytes, borrowed without mutation.</param>
    /// <param name="name">The original level filename retained in the document and format errors.</param>
    /// <returns>The existing decoded object walk and complete grid when the trailer aligns exactly.</returns>
    /// <exception cref="ArgumentNullException">The byte array is null.</exception>
    /// <exception cref="InvalidDataException">The input does not have the required generation-four header and minimum extent.</exception>
    public static LevelDocument Parse(byte[] data, string name)
    {
        ArgumentNullException.ThrowIfNull(data);
        return ParseCore(new BorrowedBinaryReader(data), name);
    }

    /// <summary>Reads the same level model from a borrowed seekable stream using bounded metadata and grid reads.</summary>
    /// <param name="source">The readable, seekable source positioned at the level's first byte.</param>
    /// <param name="name">The original filename retained in the document and format errors.</param>
    /// <param name="cancellationToken">Cancellation observed before source access, between objects/properties and during grid reads.</param>
    /// <returns>The same decoded model and incomplete-tail behavior as the byte-array parser.</returns>
    /// <exception cref="ArgumentNullException">The stream is null.</exception>
    /// <exception cref="ArgumentException">The source cannot read or seek, or its incoming position is invalid.</exception>
    /// <exception cref="InvalidDataException">The level header is invalid or its extent exceeds supported signed 32-bit offsets.</exception>
    /// <exception cref="OperationCanceledException">The source lifetime is canceled.</exception>
    /// <remarks>The source remains open and its incoming position is restored on success, failure and cancellation.
    /// Uninterpreted class-tail bytes are skipped; encoded read requests never exceed 4096 bytes. The decoded grid remains owned.</remarks>
    public static LevelDocument Parse(Stream source, string name, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var reader = new BorrowedBinaryReader(source, cancellationToken);
        var position = source.Position;
        try { return ParseCore(reader, name); }
        finally { source.Position = position; }
    }

    /// <summary>Walks source-relative metadata through one parser shared by byte arrays and borrowed streams.</summary>
    /// <param name="reader">The original byte extent and cancellation lifetime.</param>
    /// <param name="name">The source filename used by existing format diagnostics.</param>
    /// <returns>Decoded parameters, ordered object/property records, byte accounting and an exactly aligned grid.</returns>
    private static LevelDocument ParseCore(BorrowedBinaryReader reader, string name)
    {
        reader.CheckCancellation();
        if (reader.Length > int.MaxValue)
            throw new InvalidDataException($"{name}: generation-4 level offsets exceed the supported signed 32-bit range.");
        var length = (int)reader.Length;
        if (length < HeaderLength + TrailerAndGrid || ReadUInt32(reader, 0) != LevelDocument.FormatVersion)
        {
            throw new InvalidDataException($"{name}: not a generation-4 level file.");
        }

        Span<byte> scratch = stackalloc byte[ObjectPrefix];
        ReadChecked(reader, 0, scratch[..HeaderLength]);
        var parameters = new float[8];
        for (var i = 0; i < parameters.Length; i++)
        {
            parameters[i] = LittleEndian.F32(scratch, 4 + i * 4);
        }

        var objectCount = LittleEndian.U32(scratch, 36);
        var objects = new List<LevelObject>();
        var position = HeaderLength;

        for (uint i = 0; i < objectCount; i++)
        {
            reader.CheckCancellation();
            if (!LittleEndian.IsRangeWithin(position, ObjectPrefix, length))
            {
                break;
            }

            var objectStart = position;
            ReadChecked(reader, position, scratch);
            var code = LittleEndian.TagReversed(scratch, 0);
            var className = Slot(scratch.Slice(CodeSlot, ClassNameSlot));
            var objectName = Slot(scratch.Slice(CodeSlot + ClassNameSlot, NameSlot));
            var propertyCount = LittleEndian.U16(scratch, CodeSlot + ClassNameSlot + NameSlot + RuntimeWords);
            position += ObjectPrefix;

            if (!LittleEndian.IsRangeWithin(position, (long)propertyCount * PropertyRecord, length))
            {
                position = objectStart;
                break;
            }

            var properties = new List<Gen4Property>(propertyCount);
            for (var p = 0; p < propertyCount; p++)
            {
                ReadChecked(reader, position, scratch[..PropertyRecord]);
                var key = Slot(scratch[..KeySlot]);
                var value = Slot(scratch.Slice(KeySlot, ValueSlot));
                properties.Add(new Gen4Property(key, value));
                position += PropertyRecord;
            }

            var (tailLength, animCount) = Tail(className, reader, position);
            if (tailLength < 0 || !LittleEndian.IsRangeWithin(position, tailLength, length))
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
        if (objects.Count == objectCount && position == length - TrailerAndGrid && ReadByte(reader, position) == 0x01)
        {
            grid = new byte[LevelDocument.WalkGridBytes];
            for (var offset = 0; offset < grid.Length; offset += GridReadBytes)
                ReadChecked(reader, position + 1 + offset, grid.AsSpan(offset, Math.Min(GridReadBytes, grid.Length - offset)));
            consumed = length;
        }

        reader.CheckCancellation();
        return new LevelDocument
        {
            Name = name,
            Version = LevelDocument.FormatVersion,
            Parameters = parameters,
            Objects = objects,
            WalkGrid = grid,
            Length = length,
            BytesConsumed = consumed
        };
    }

    /// <summary>
    ///     Whether a candidate extensionless file is a level file. Rejects, among other things, the
    ///     empty files alongside the <c>Levelfile</c> directories.
    /// </summary>
    /// <param name="data">The complete candidate bytes.</param>
    /// <returns>Whether the same header, object-count, class-prefix and trailer checks admit this candidate.</returns>
    public static bool IsLevelFile(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return IsLevelFileCore(new BorrowedBinaryReader(data));
    }

    /// <summary>Applies the existing candidate checks using bounded reads without loading its object tails or grid.</summary>
    /// <param name="source">The borrowed readable, seekable candidate at its first byte.</param>
    /// <param name="cancellationToken">Cancellation checked before access and between metadata reads.</param>
    /// <returns>Whether the source satisfies the byte-array sniffer's exact admission rules.</returns>
    /// <exception cref="ArgumentNullException">The stream is null.</exception>
    /// <exception cref="ArgumentException">The stream cannot read or seek, or its incoming position is invalid.</exception>
    /// <exception cref="OperationCanceledException">The source lifetime is canceled.</exception>
    /// <remarks>The source remains open and its incoming position is restored for every outcome.</remarks>
    public static bool IsLevelFile(Stream source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var reader = new BorrowedBinaryReader(source, cancellationToken);
        var position = source.Position;
        try { return IsLevelFileCore(reader); }
        finally { source.Position = position; }
    }

    /// <summary>Shares the unchanged format sniff between in-memory and stream-backed candidates.</summary>
    /// <param name="reader">The borrowed candidate extent.</param>
    /// <returns>True only for the established header, trailer, count and class-prefix combination.</returns>
    private static bool IsLevelFileCore(BorrowedBinaryReader reader)
    {
        reader.CheckCancellation();
        if (reader.Length <= HeaderLength + TrailerAndGrid || reader.Length > int.MaxValue ||
            ReadUInt32(reader, 0) != LevelDocument.FormatVersion ||
            ReadByte(reader, reader.Length - TrailerAndGrid) != 0x01 ||
            ReadUInt32(reader, 36) is not (>= 1 and <= 4096)) return false;
        Span<byte> className = stackalloc byte[ClassNameSlot];
        ReadChecked(reader, HeaderLength + CodeSlot, className);
        return Slot(className).StartsWith(GameObjectPrefix, StringComparison.Ordinal);
    }

    /// <summary>The bytes of the class tail, and the animation count when the tail carries one.</summary>
    /// <param name="className">The original inheritance-name slot.</param>
    /// <param name="reader">The complete borrowed level extent.</param>
    /// <param name="tailStart">The position following this object's properties.</param>
    /// <returns>The recognized tail length and animation count, or negative length when walking must stop.</returns>
    private static (int Length, int AnimCount) Tail(string className, BorrowedBinaryReader reader, int tailStart)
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
            if (!LittleEndian.IsRangeWithin(tailStart, AnimCountOffset + 4, reader.Length))
            {
                return (-1, 0);
            }

            var storedCount = ReadUInt32(reader, tailStart + AnimCountOffset);
            var tailLength = ObjectTailBase + (long)AnimStride * storedCount;
            var availableBeforeTrailer = reader.Length - TrailerAndGrid - tailStart;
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
    /// <param name="span">The exact fixed-width source slot.</param>
    /// <returns>The unchanged Windows-1252 text preceding its first zero byte.</returns>
    private static string Slot(ReadOnlySpan<byte> span)
    {
        var end = span.IndexOf((byte)0);
        return Windows1252.GetString(end < 0 ? span : span[..end]);
    }

    /// <summary>Reads one unsigned header or animation-count word without allocating encoded storage.</summary>
    /// <param name="reader">The borrowed source.</param>
    /// <param name="offset">The source-relative word position.</param>
    /// <returns>The exact little-endian unsigned value.</returns>
    private static uint ReadUInt32(BorrowedBinaryReader reader, int offset)
    {
        Span<byte> word = stackalloc byte[4];
        ReadChecked(reader, offset, word);
        return LittleEndian.U32(word, 0);
    }

    /// <summary>Reads the original trailer marker without retaining surrounding grid bytes.</summary>
    /// <param name="reader">The borrowed source.</param>
    /// <param name="offset">The source-relative marker position.</param>
    /// <returns>The exact stored byte.</returns>
    private static byte ReadByte(BorrowedBinaryReader reader, long offset)
    {
        Span<byte> value = stackalloc byte[1];
        ReadChecked(reader, offset, value);
        return value[0];
    }

    /// <summary>Observes cancellation around a bounded shared read, including after its last partial read completes.</summary>
    /// <param name="reader">The existing borrowed input and source token.</param>
    /// <param name="offset">The source-relative position.</param>
    /// <param name="destination">The exact bounded metadata or owned-grid portion to fill.</param>
    private static void ReadChecked(BorrowedBinaryReader reader, long offset, scoped Span<byte> destination)
    {
        reader.Read(offset, destination);
        reader.CheckCancellation();
    }
}
