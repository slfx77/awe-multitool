using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>Which engine generation wrote a scene.</summary>
public enum SceneGeneration
{
    /// <summary>
    /// The pre-rendered isometric games — <c>.scn</c>, <c>.scn3</c> and <c>.stoo</c>. The record
    /// stream starts at byte zero with the camera, and art is named against a sibling container.
    /// </summary>
    Generation2 = 2,

    /// <summary>
    /// The container-free games — <c>.sb4</c> and <c>.sb5</c>. A <c>SCEN</c> preamble carries the
    /// scene's own path, and art is named as a path relative to the install.
    /// </summary>
    Generation3 = 3,
}

/// <summary>One serialised object in a scene's record stream.</summary>
public sealed class SceneRecord
{
    /// <summary>
    /// The class code as the engine names it, e.g. <c>2DOB</c> or <c>GRID</c>.
    /// </summary>
    /// <remarks>
    /// Stored as a little-endian integer, so on disc it reads backwards: <c>BOD2</c> and
    /// <c>DIRG</c>. <see cref="LittleEndian.TagReversed"/> turns it back the right way round once,
    /// here, so nothing downstream has to remember which way it is looking at.
    /// </remarks>
    public required string Code { get; init; }

    /// <summary>
    /// The <c>u16</c> after the code. A class version for most records — <c>2DOB</c> is 17 in
    /// <i>Employee of the Month</i> and 40 in <i>Lights, Camera, Pants!</i> — but see
    /// <see cref="SceneRecordTable"/> for the classes that carry no version at all and whose word
    /// is something else entirely.
    /// </summary>
    public required int Version { get; init; }

    /// <summary>Byte offset of the record's code within the file.</summary>
    public required int Offset { get; init; }

    /// <summary>The record's total length, including its code and version word.</summary>
    public required int Length { get; init; }

    /// <summary>
    /// How many 512-byte blocks the record carries beyond its tabled size, which is zero for all
    /// but a handful of generation-3 records. See <see cref="SceneFile"/> on how it is resolved.
    /// </summary>
    public required int ExtraBlocks { get; init; }

    /// <summary>The record's bytes, code and version word included.</summary>
    public required ReadOnlyMemory<byte> Data { get; init; }

    /// <summary>
    /// Untagged bytes consumed by the most-derived serializer after this tagged chunk. Currently
    /// only LCP's ITEM/INVI trailer uses it; <see cref="Length"/> and <see cref="Data"/> continue to
    /// describe the tagged record itself.
    /// </summary>
    public ReadOnlyMemory<byte> TrailingData { get; init; }

    /// <summary>The number of bytes in <see cref="TrailingData"/>.</summary>
    public int TrailingLength => TrailingData.Length;

    /// <summary>
    /// The NUL-terminated string in the slot after the version word, or an empty string when the
    /// slot holds nothing. This is what a <c>2DOB</c> names its art with.
    /// </summary>
    public string Name => ReadName(Data.Span);

    private static string ReadName(ReadOnlySpan<byte> record)
    {
        if (record.Length <= NameSlot)
        {
            return "";
        }

        // Capped at the widest slot any class uses. The terminator is always there in practice, but
        // without the cap a class whose slot happened to be full would read the fields after it as
        // more of the name — and for a camera carrying a tile map, that is 30,000 bytes of it.
        var slot = record[NameSlot..];
        if (slot.Length > MaxNameSlot)
        {
            slot = slot[..MaxNameSlot];
        }

        var end = slot.IndexOf((byte)0);
        return Windows1252.GetString(end < 0 ? slot : slot[..end]);
    }

    /// <summary>Where a record's inline name begins: straight after the code and version word.</summary>
    internal const int NameSlot = 6;

    /// <summary>
    /// The widest name slot in the corpus: 32 bytes in generation 2 and 256 in generation 3, which
    /// is where a body's texture path goes.
    /// </summary>
    private const int MaxNameSlot = 256;
}

/// <summary>A parsed scene file.</summary>
public sealed class SceneDocument
{
    /// <summary>The name this scene was parsed under, for error messages.</summary>
    public required string Name { get; init; }

    public required SceneGeneration Generation { get; init; }

    /// <summary>
    /// The path the file writes for itself, e.g. <c>Scenes\SBHouse\SBSink.sb4</c>. Generation 2
    /// writes no such thing, so it is empty there.
    /// </summary>
    public required string SelfPath { get; init; }

    /// <summary>Every record read, in file order.</summary>
    public required IReadOnlyList<SceneRecord> Records { get; init; }

    /// <summary>
    /// Whether a generation-3 file carried its mandatory terminal <c>DONE</c>. Generation 2 has no
    /// terminator and therefore reports <see langword="false"/> here without being incomplete.
    /// </summary>
    public required bool HasTerminator { get; init; }

    /// <summary>
    /// Bytes consumed by the preamble, records and recognized terminal framing. Equal to the file
    /// length for a scene that read cleanly, and the format's only integrity check — see the remarks
    /// on <see cref="SceneFile"/>.
    /// </summary>
    public required int BytesConsumed { get; init; }

    /// <summary>The file's length, so a caller can weigh <see cref="BytesConsumed"/> against it.</summary>
    public required int Length { get; init; }

    /// <summary>Whether the record stream and its generation-specific framing are both complete.</summary>
    public bool IsComplete => BytesConsumed == Length &&
        (Generation == SceneGeneration.Generation2 || HasTerminator);

    /// <summary>Every record carrying one class code.</summary>
    public IEnumerable<SceneRecord> OfCode(string code) =>
        Records.Where(record => string.Equals(record.Code, code, StringComparison.Ordinal));
}

/// <summary>
/// Reader for the scene files of the five games that have them: <c>.scn</c>, <c>.scn3</c>,
/// <c>.stoo</c>, <c>.sb4</c> and <c>.sb5</c>.
/// </summary>
/// <remarks>
/// <para>Specification and evidence trail: <c>docs/formats/awe-scene-files.md</c>.</para>
/// <para>
/// A scene is a flat stream of serialised C++ objects. Each is a four-character class code stored
/// as a little-endian integer, a <c>u16</c> class version, and a fixed body — no length prefix or
/// directory. Generation 3 adds a <c>SCEN</c> preamble holding the scene's own path in a 256-byte
/// slot and closes the stream with the four-byte <c>DONE</c> sentinel.
/// </para>
/// <para>
/// With no length on any record, <see cref="SceneDocument.BytesConsumed"/> is the format's only
/// integrity signal: every byte before generation 3's <c>DONE</c> sentinel belongs to one record, so
/// a wrong fixed length misses the boundary. That proves the tabled generation-2 walk. Generation 3's
/// fallback can have more than one block allocation that closes, so closure there is necessary but
/// is not proof that the guessed allocation is unique.
/// </para>
/// <para>
/// Nineteen record shapes have field-backed lengths rather than only tabled ones. <c>GRID</c> states
/// its raster extent; the camera carries an optional minigame tile map; <c>MUSC</c>'s word is a
/// 512-byte block count rather than a class version; <c>MODL</c>, <c>ANIM</c>, <c>WALK</c>,
/// <c>IDLE</c>, and <c>EVNT</c> carry explicit counts; and ten generation-3 root classes carry two
/// dynamically separated list counts in one of two inherited layouts. Other generation-3 records
/// also grow in whole 512-byte blocks, but their count fields remain unknown. The reader resolves
/// those by requiring the stream to close on a record boundary — which is a search, and is why
/// <see cref="SceneRecord.ExtraBlocks"/> is reported rather than hidden.
/// </para>
/// </remarks>
public static class SceneFile
{
    /// <summary>The generation-3 preamble: the <c>SCEN</c> code and a 256-byte path slot.</summary>
    private const int Gen3PreambleLength = 4 + 256;

    /// <summary>The code that opens a generation-3 file, before reversal.</summary>
    private const string SceneCode = "SCEN";

    /// <summary>The code every scene's first record carries.</summary>
    private const string CameraCode = "CAMR";

    /// <summary>The walk raster, whose length is a function of the extent it declares.</summary>
    private const string GridCode = "GRID";

    /// <summary>The generation-3 music record, whose word is its block count.</summary>
    private const string MusicCode = "MUSC";

    /// <summary>The generation-3 model record, whose versions carry an explicit block count.</summary>
    private const string ModelCode = "MODL";

    private const int ModelBlockCountOffset = 10;

    /// <summary>Generation-3 root records with two variable-length string lists.</summary>
    private const string SpotCode = "SPOT";
    private const string Actor2dCode = "2DAN";
    private const string Object2dCode = "2DOB";
    private const string MovieCode = "MOVI";
    private const string BinkCode = "BINK";
    private const string NpcCode = "NPCX";
    private const string ItemCode = "ITEM";
    private const string PlayerCharacterCode = "PCXX";
    private const string InventoryCode = "INVI";
    private const string DoorCode = "DOOR";

    /// <summary>The Movie's separately tagged idle-script list.</summary>
    private const string IdleCode = "IDLE";
    private const string AnimationCode = "ANIM";
    private const string WalkCode = "WALK";
    private const string EventCode = "EVNT";

    private const int CompactDynamicRootVersion = 40;
    private const int CompactFirstCountOffset = 866;
    private const int CompactFirstListOffset = 868;
    private const int CompactFixedLength = 1420;
    private const int ExtendedDynamicRootVersion = 43;
    private const int ExtendedFirstCountOffset = 878;
    private const int ExtendedFirstListOffset = 880;
    private const int ExtendedFixedLength = 1432;
    private const int IdleBlockCountOffset = 8;
    private const int MovieIdleFixedLength = 10;
    private const int LcpIdleFixedLength = 34;
    private const int WalkEntryLength = 26;
    private const int ItemTrailerLength = sizeof(uint) + 20;

    /// <summary>The four-byte sentinel that closes every generation-3 record stream.</summary>
    private const string DoneCode = "DONE";

    private const int DoneLength = 4;

    /// <summary>
    /// Where the camera's tile-map flag sits, whatever the class version. The two
    /// <i>Employee of the Month</i> cameras are 272 and 274 bytes long and so end before it, which
    /// is exactly why that game has no minigame tile map.
    /// </summary>
    private const int TileMapFlagOffset = 274;

    /// <summary>The block size the growable generation-3 records step in.</summary>
    private const int BlockSize = 512;

    /// <summary>
    /// The number of block counts the fallback resolver tries: zero through 39. The cap covers the
    /// staged corpus while stopping a malformed file from turning the search into a long walk over
    /// nothing.
    /// </summary>
    private const int MaxBlocks = 40;

    /// <summary>The shortest possible record: a code and its version word.</summary>
    private const int MinRecordLength = 6;

    /// <summary>Whether these bytes open like a scene file.</summary>
    public static bool IsScene(ReadOnlySpan<byte> data)
    {
        if (data.Length < Gen3PreambleLength)
        {
            return data.Length >= MinRecordLength && OpensWith(data, 0, CameraCode);
        }

        return OpensWith(data, 0, CameraCode) ||
               (OpensWith(data, 0, SceneCode) && OpensWith(data, Gen3PreambleLength, CameraCode));
    }

    /// <summary>Reads a scene, taking what it can when the stream will not close.</summary>
    /// <exception cref="InvalidDataException">The file does not open with a scene or camera record.</exception>
    public static SceneDocument Parse(byte[] data, string name = "scene")
    {
        ArgumentNullException.ThrowIfNull(data);

        var generation = ReadGeneration(data, name);
        var start = generation == SceneGeneration.Generation3 ? Gen3PreambleLength : 0;
        var hasTerminator = generation == SceneGeneration.Generation3 && HasDoneTerminator(data, start);
        var end = hasTerminator ? data.Length - DoneLength : data.Length;
        var dialect = generation == SceneGeneration.Generation3
            ? ReadDialect(data)
            : SceneDialect.Other;
        var records = Walk(data, start, end, dialect, out var hasCompleteRecordStream);
        var consumed = Consumed(records, start);

        // DONE is framing, not a record: it has no version word and must not leak into the object
        // list, but a clean walk that reaches it has consumed the whole file.
        if (hasTerminator && hasCompleteRecordStream && consumed == end)
        {
            consumed = data.Length;
        }

        return new SceneDocument
        {
            Name = name,
            Generation = generation,
            SelfPath = generation == SceneGeneration.Generation3 ? ReadSelfPath(data) : "",
            Records = records,
            HasTerminator = hasTerminator,
            BytesConsumed = consumed,
            Length = data.Length,
        };
    }

    /// <summary>
    /// The known length of one record, or <see langword="null"/> when its class is unknown. Includes
    /// field-backed variable data such as <c>GRID</c>, <c>CAMR</c>, <c>MUSC</c>, <c>MODL</c>, the
    /// generation-3 derived chunks, and the two dynamic-root layouts, but excludes fallback-guessed
    /// blocks.
    /// </summary>
    internal static int? BaseLength(ReadOnlySpan<byte> data, int offset) =>
        BaseLength(data, offset, ReadDialect(data));

    private static int? BaseLength(
        ReadOnlySpan<byte> data,
        int offset,
        SceneDialect dialect)
    {
        if (!LittleEndian.IsRangeWithin(offset, MinRecordLength, data.Length))
        {
            return null;
        }

        var code = LittleEndian.TagReversed(data, offset);
        var version = LittleEndian.U16(data, offset + 4);

        return code switch
        {
            GridCode => GridLength(data, offset),
            CameraCode => CameraLength(data, offset, version),
            MusicCode => MusicLength(version),
            ModelCode => ModelLength(data, offset, version),
            SpotCode or Actor2dCode or Object2dCode or MovieCode or BinkCode
                when version == CompactDynamicRootVersion =>
                DynamicRootLength(
                    data,
                    offset,
                    CompactFirstCountOffset,
                    CompactFirstListOffset,
                    CompactFixedLength),
            NpcCode or ItemCode or PlayerCharacterCode or InventoryCode or DoorCode
                when version == ExtendedDynamicRootVersion =>
                DynamicRootLength(
                    data,
                    offset,
                    ExtendedFirstCountOffset,
                    ExtendedFirstListOffset,
                    ExtendedFixedLength),
            AnimationCode when IsGeneration3(dialect) => AnimationLength(data, offset, version),
            WalkCode when IsGeneration3(dialect) =>
                SignedCountLength(data, offset, version, MinRecordLength, WalkEntryLength),
            IdleCode when dialect == SceneDialect.Movie && version is 0 or 1 =>
                IdleLength(data, offset, MovieIdleFixedLength),
            IdleCode when dialect == SceneDialect.LightsCameraPants && version == 0 =>
                IdleLength(data, offset, LcpIdleFixedLength),
            EventCode when IsGeneration3(dialect) =>
                SignedCountLength(data, offset, version, MinRecordLength, BlockSize),
            _ => SceneRecordTable.Default.SizeOf(code, version),
        };
    }

    /// <summary>
    /// <c>MUSC</c> carries no class version: the word after its tag is the number of 512-byte blocks
    /// following the six-byte header.
    /// </summary>
    private static int MusicLength(int blocks) => MinRecordLength + (blocks * BlockSize);

    /// <summary><c>MODL</c> stores its 512-byte block count at +10 in both known versions.</summary>
    private static int? ModelLength(ReadOnlySpan<byte> data, int offset, int version)
    {
        var fixedPart = SceneRecordTable.Default.SizeOf(ModelCode, version);
        if (fixedPart is null)
        {
            return fixedPart;
        }

        if (!LittleEndian.IsRangeWithin(offset + ModelBlockCountOffset, 2, data.Length))
        {
            return null;
        }

        var blocks = LittleEndian.U16(data, offset + ModelBlockCountOffset);
        return fixedPart.Value + (blocks * BlockSize);
    }

    /// <summary>
    /// Generation-3's dynamic roots store two lists of pairs of 256-byte strings. The second count
    /// follows the first list, so its own address is data-dependent. The fixed length includes both
    /// count words and the 550 fixed bytes after list two.
    /// </summary>
    private static int? DynamicRootLength(
        ReadOnlySpan<byte> data,
        int offset,
        int firstCountOffset,
        int firstListOffset,
        int fixedLength)
    {
        if (!LittleEndian.IsRangeWithin(
                (long)offset + firstCountOffset, sizeof(ushort), data.Length))
        {
            return null;
        }

        var firstCount = LittleEndian.U16(data, offset + firstCountOffset);
        if (firstCount > short.MaxValue)
        {
            return null;
        }

        var secondCountOffset = (long)offset + firstListOffset +
            ((long)firstCount * BlockSize);
        if (secondCountOffset > int.MaxValue ||
            !LittleEndian.IsRangeWithin(secondCountOffset, sizeof(ushort), data.Length))
        {
            return null;
        }

        var secondCount = LittleEndian.U16(data, (int)secondCountOffset);
        if (secondCount > short.MaxValue)
        {
            return null;
        }

        var length = (long)fixedLength +
            ((long)(firstCount + secondCount) * BlockSize);
        return length <= int.MaxValue &&
            LittleEndian.IsRangeWithin(offset, length, data.Length)
                ? (int)length
                : null;
    }

    /// <summary>
    /// Generation 3 writes <c>ANIM</c>'s schema count in the word after its tag. The first eight
    /// fields have fixed widths; every later field is a 384-byte string tuple.
    /// </summary>
    private static int? AnimationLength(ReadOnlySpan<byte> data, int offset, int fields)
    {
        // Both writers always emit the eight fixed fields. Their loaders have compatibility
        // branches below eight, but no staged writer-produced chunk uses that malformed domain.
        if (fields is < 8 or > short.MaxValue)
        {
            return null;
        }

        return SignedCountLength(
            data,
            offset,
            fields - 8,
            fixedLength: 32,
            itemLength: 384);
    }

    /// <summary>
    /// Movie and LCP both write an <c>IDLE</c> string-pair count at +8. Movie ends after the list;
    /// LCP appends a <c>u32</c> and 20-byte string, so its fixed length is 24 bytes larger.
    /// </summary>
    private static int? IdleLength(ReadOnlySpan<byte> data, int offset, int fixedLength)
    {
        if (!LittleEndian.IsRangeWithin(
                (long)offset + IdleBlockCountOffset, sizeof(ushort), data.Length))
        {
            return null;
        }

        var blocks = LittleEndian.U16(data, offset + IdleBlockCountOffset);
        if (blocks > short.MaxValue)
        {
            return null;
        }

        return SignedCountLength(data, offset, blocks, fixedLength, BlockSize);
    }

    private static int? SignedCountLength(
        ReadOnlySpan<byte> data,
        int offset,
        int count,
        int fixedLength,
        int itemLength)
    {
        if (count is < 0 or > short.MaxValue)
        {
            return null;
        }

        var length = (long)fixedLength + ((long)count * itemLength);
        return length <= int.MaxValue &&
            LittleEndian.IsRangeWithin(offset, length, data.Length)
                ? (int)length
                : null;
    }

    /// <summary>
    /// The walk raster: <c>f32 halfExtent</c>, <c>f32 cellSize</c>, <c>f32 origin[3]</c>, then one
    /// byte per cell over a square of <c>2 * halfExtent</c> a side.
    /// </summary>
    /// <remarks>
    /// The floats start at +4, not +6: this record carries no version word, and the <c>u16</c> that
    /// would be one is the low half of the extent. Every generation-2 scene holds exactly two of
    /// these, and in all 394 the second is the unauthored 40-byte default — an extent of 2, which
    /// is a four-by-four grid of zeroes.
    /// </remarks>
    private static int? GridLength(ReadOnlySpan<byte> data, int offset)
    {
        if (!LittleEndian.IsRangeWithin(offset, SceneWalkGrid.HeaderLength, data.Length))
        {
            return null;
        }

        var halfExtent = LittleEndian.F32(data, offset + 4);
        if (!float.IsInteger(halfExtent) || halfExtent < 0.5f || halfExtent > 512f)
        {
            return null;
        }

        var side = (int)halfExtent * 2;
        return SceneWalkGrid.HeaderLength + (side * side);
    }

    /// <summary>
    /// The camera: a fixed part whose length is the class version's, then a minigame tile map when
    /// the flag at <see cref="TileMapFlagOffset"/> says so.
    /// </summary>
    private static int? CameraLength(ReadOnlySpan<byte> data, int offset, int version)
    {
        if (SceneRecordTable.Default.CameraBase(version) is not { } fixedPart ||
            !LittleEndian.IsRangeWithin(offset, fixedPart, data.Length))
        {
            return null;
        }

        if (fixedPart < TileMapFlagOffset + 2 ||
            LittleEndian.U16(data, offset + TileMapFlagOffset) != 1)
        {
            return fixedPart;
        }

        if (!LittleEndian.IsRangeWithin(offset + fixedPart, SceneTileMap.HeaderLength, data.Length))
        {
            return null;
        }

        var width = LittleEndian.U16(data, offset + fixedPart);
        var height = LittleEndian.U16(data, offset + fixedPart + 2);
        if (width is 0 or > SceneTileMap.MaxSide || height is 0 or > SceneTileMap.MaxSide)
        {
            return null;
        }

        return fixedPart + SceneTileMap.HeaderLength + (width * height);
    }

    private static SceneGeneration ReadGeneration(ReadOnlySpan<byte> data, string name)
    {
        if (OpensWith(data, 0, CameraCode))
        {
            return SceneGeneration.Generation2;
        }

        if (OpensWith(data, 0, SceneCode))
        {
            return SceneGeneration.Generation3;
        }

        throw new InvalidDataException(
            $"'{name}': opens with '{Describe(data)}' rather than a {SceneCode} or {CameraCode} record, " +
            $"so it is not a scene file.");
    }

    private static string Describe(ReadOnlySpan<byte> data) =>
        data.Length >= 4 ? LittleEndian.TagReversed(data, 0) : "";

    private static bool OpensWith(ReadOnlySpan<byte> data, int offset, string code) =>
        LittleEndian.IsRangeWithin(offset, 4, data.Length) &&
        string.Equals(LittleEndian.TagReversed(data, offset), code, StringComparison.Ordinal);

    private static string ReadSelfPath(ReadOnlySpan<byte> data)
    {
        var slot = data.Slice(4, Gen3PreambleLength - 4);
        var end = slot.IndexOf((byte)0);
        return Windows1252.GetString(end < 0 ? slot : slot[..end]);
    }

    private static SceneDialect ReadDialect(ReadOnlySpan<byte> data)
    {
        if (data.Length < Gen3PreambleLength || !OpensWith(data, 0, SceneCode))
        {
            return SceneDialect.Other;
        }

        var selfPath = ReadSelfPath(data);
        if (selfPath.EndsWith(".sb4", StringComparison.OrdinalIgnoreCase))
        {
            return SceneDialect.Movie;
        }

        return selfPath.EndsWith(".sb5", StringComparison.OrdinalIgnoreCase)
            ? SceneDialect.LightsCameraPants
            : SceneDialect.Other;
    }

    private static bool IsGeneration3(SceneDialect dialect) =>
        dialect is SceneDialect.Movie or SceneDialect.LightsCameraPants;

    private static bool CanReadComposite(
        string code,
        int version,
        SceneDialect dialect,
        CompositeStage state)
    {
        if (dialect != SceneDialect.LightsCameraPants)
        {
            return true;
        }

        if (state != CompositeStage.None)
        {
            if (!string.Equals(code, ExpectedCompositeCode(state), StringComparison.Ordinal))
            {
                return false;
            }

            return state switch
            {
                CompositeStage.ItemModel or CompositeStage.NpcModel or CompositeStage.PcModel or
                    CompositeStage.DoorModel => version == 3,
                CompositeStage.ItemAnimation or CompositeStage.NpcAnimation or
                    CompositeStage.PcAnimation or CompositeStage.DoorAnimation =>
                    version is >= 8 and <= short.MaxValue,
                CompositeStage.NpcIdle => version == 0,
                _ => true,
            };
        }

        // In LCP these tags are derived suffixes, not independent scene-level objects. Requiring
        // their owner chain prevents a fallback landing inside payload from manufacturing one.
        return code is not (AnimationCode or WalkCode or IdleCode);
    }

    private static string ExpectedCompositeCode(CompositeStage state) =>
        state switch
        {
            CompositeStage.ItemModel or CompositeStage.NpcModel or CompositeStage.PcModel or
                CompositeStage.DoorModel => ModelCode,
            CompositeStage.ItemAnimation or CompositeStage.NpcAnimation or
                CompositeStage.PcAnimation or CompositeStage.DoorAnimation => AnimationCode,
            CompositeStage.NpcWalk or CompositeStage.PcWalk => WalkCode,
            CompositeStage.NpcIdle => IdleCode,
            _ => "",
        };

    private static int CompositeTrailingLength(
        SceneDialect dialect,
        CompositeStage state) =>
        dialect == SceneDialect.LightsCameraPants && state == CompositeStage.ItemAnimation
            ? ItemTrailerLength
            : 0;

    private static CompositeStage NextCompositeState(
        SceneDialect dialect,
        CompositeStage state,
        string code,
        int version)
    {
        if (dialect != SceneDialect.LightsCameraPants)
        {
            return CompositeStage.None;
        }

        return state switch
        {
            CompositeStage.ItemModel => CompositeStage.ItemAnimation,
            CompositeStage.ItemAnimation => CompositeStage.None,
            CompositeStage.NpcModel => CompositeStage.NpcAnimation,
            CompositeStage.NpcAnimation => CompositeStage.NpcWalk,
            CompositeStage.NpcWalk => CompositeStage.NpcIdle,
            CompositeStage.NpcIdle => CompositeStage.None,
            CompositeStage.PcModel => CompositeStage.PcAnimation,
            CompositeStage.PcAnimation => CompositeStage.PcWalk,
            CompositeStage.PcWalk => CompositeStage.None,
            CompositeStage.DoorModel => CompositeStage.DoorAnimation,
            CompositeStage.DoorAnimation => CompositeStage.None,
            _ when version != ExtendedDynamicRootVersion => CompositeStage.None,
            _ => code switch
            {
                ItemCode or InventoryCode => CompositeStage.ItemModel,
                NpcCode => CompositeStage.NpcModel,
                PlayerCharacterCode => CompositeStage.PcModel,
                DoorCode => CompositeStage.DoorModel,
                _ => CompositeStage.None,
            },
        };
    }

    /// <summary>
    /// Walks the record stream, preferring the reading where no record grows.
    /// </summary>
    /// <remarks>
    /// The straight walk is tried first and answers for all 394 generation-2 scenes and most of the
    /// generation-3 ones. Only when it fails does the resolver search the block counts, so the
    /// common path pays nothing for a case it never meets, and a scene that grows is still read
    /// rather than abandoned.
    /// </remarks>
    private static bool HasDoneTerminator(ReadOnlySpan<byte> data, int start) =>
        start == Gen3PreambleLength && data.Length >= start + DoneLength &&
        OpensWith(data, data.Length - DoneLength, DoneCode);

    private static List<SceneRecord> Walk(
        byte[] data,
        int start,
        int end,
        SceneDialect dialect,
        out bool isComplete)
    {
        var straight = Read(
            data,
            start,
            end,
            resolveBlocks: false,
            dialect,
            out var straightIsComplete);
        if (straightIsComplete)
        {
            isComplete = true;
            return straight;
        }

        var resolved = Read(
            data,
            start,
            end,
            resolveBlocks: true,
            dialect,
            out var resolvedIsComplete);
        isComplete = resolvedIsComplete;
        return resolvedIsComplete ? resolved : straight;
    }

    private static int Consumed(List<SceneRecord> records, int start) =>
        records.Count > 0
            ? records[^1].Offset + records[^1].Length + records[^1].TrailingLength
            : start;

    /// <summary>
    /// Reads records from <paramref name="start"/>, backtracking over block counts when asked.
    /// </summary>
    /// <remarks>
    /// Written as an explicit stack rather than recursion: a large scene holds thousands of records
    /// and the search would otherwise be thousands of frames deep. <c>exhausted</c> remembers the
    /// offsets already proven to lead nowhere, which is what keeps the search linear instead of
    /// exponential.
    /// </remarks>
    private static List<SceneRecord> Read(
        byte[] data,
        int start,
        int end,
        bool resolveBlocks,
        SceneDialect dialect,
        out bool isComplete)
    {
        var records = new List<SceneRecord>();
        var blocks = new List<int>();
        var beforeStates = new List<CompositeStage>();
        var exhausted = new HashSet<(int Offset, CompositeStage State)>();
        var limit = resolveBlocks ? MaxBlocks : 1;
        var offset = start;
        var block = 0;
        var state = CompositeStage.None;

        // Reaching the physical boundary is success only when an inherited LCP serializer chain is
        // also finished. A root at EOF has consumed the bytes, but it has not produced a valid
        // object stream if its mandatory MODL/ANIM/etc. suffix is absent.
        while (offset < end || state != CompositeStage.None)
        {
            var canRead = LittleEndian.IsRangeWithin(offset, MinRecordLength, end);
            var code = canRead ? LittleEndian.TagReversed(data, offset) : "";
            var version = canRead ? LittleEndian.U16(data, offset + 4) : 0;
            canRead = canRead && CanReadComposite(code, version, dialect, state);
            var trailingLength = canRead
                ? CompositeTrailingLength(dialect, state)
                : 0;
            var nextState = canRead
                ? NextCompositeState(dialect, state, code, version)
                : state;
            var length = canRead
                ? Extend(
                    data,
                    offset,
                    end,
                    ref block,
                    limit,
                    trailingLength,
                    nextState,
                    exhausted,
                    dialect)
                : 0;
            if (length > 0)
            {
                records.Add(Build(data, offset, length, trailingLength, block));
                blocks.Add(block);
                beforeStates.Add(state);
                state = nextState;
                offset += length + trailingLength;
                block = 0;
                continue;
            }

            // Nothing fits here, so this offset can never start a record: say so, then reopen the
            // record before it on its next block count. With no record before it, the walk is over.
            exhausted.Add((offset, state));
            if (!resolveBlocks || records.Count == 0)
            {
                break;
            }

            offset = records[^1].Offset;
            block = blocks[^1] + 1;
            state = beforeStates[^1];
            records.RemoveAt(records.Count - 1);
            blocks.RemoveAt(blocks.Count - 1);
            beforeStates.RemoveAt(beforeStates.Count - 1);
        }

        isComplete = offset == end && state == CompositeStage.None;
        return records;
    }

    /// <summary>
    /// The record length at <paramref name="offset"/> for the first block count from
    /// <paramref name="block"/> that both fits inside the file and lands somewhere not already
    /// proven dead, or 0 when none does.
    /// </summary>
    /// <remarks>
    /// Skipping the dead landings here rather than at the call site is what makes the search
    /// complete: a record whose first block count leads nowhere still has its longer readings tried,
    /// where returning the first fitting length would abandon the whole offset on one bad landing.
    /// </remarks>
    private static int Extend(
        byte[] data,
        int offset,
        int end,
        ref int block,
        int limit,
        int trailingLength,
        CompositeStage nextState,
        HashSet<(int Offset, CompositeStage State)> exhausted,
        SceneDialect dialect)
    {
        if (BaseLength(data, offset, dialect) is not { } baseLength ||
            baseLength < MinRecordLength)
        {
            return 0;
        }

        // Field-backed records already state their exact block counts. Letting the fallback add
        // another guessed block would turn a field-backed length back into the ambiguity they
        // remove.
        var code = LittleEndian.TagReversed(data, offset);
        var version = LittleEndian.U16(data, offset + 4);
        if (HasExactBlockCount(code, version, dialect))
        {
            limit = 1;
        }

        for (; block < limit; block++)
        {
            var candidateLength = (long)baseLength + ((long)block * BlockSize);
            if (candidateLength > int.MaxValue)
            {
                break;
            }

            var length = (int)candidateLength;
            var advance = candidateLength + trailingLength;

            // Past the end of the record stream, and every longer reading is further past it. The
            // four-byte DONE sentinel is deliberately outside this bound, so no table row can
            // absorb it as payload.
            if (!LittleEndian.IsRangeWithin(offset, advance, end))
            {
                break;
            }

            var landing = offset + (int)advance;
            if (!exhausted.Contains((landing, nextState)))
            {
                return length;
            }
        }

        return 0;
    }

    private static bool HasExactBlockCount(
        string code,
        int version,
        SceneDialect dialect) =>
        code switch
        {
            GridCode or CameraCode or MusicCode or ModelCode => true,
            SpotCode or Actor2dCode or Object2dCode or MovieCode or BinkCode
                when version == CompactDynamicRootVersion => true,
            NpcCode or ItemCode or PlayerCharacterCode or InventoryCode or DoorCode
                when version == ExtendedDynamicRootVersion => true,
            AnimationCode or WalkCode when IsGeneration3(dialect) => true,
            IdleCode when dialect == SceneDialect.Movie && version is 0 or 1 => true,
            IdleCode when dialect == SceneDialect.LightsCameraPants && version == 0 => true,
            EventCode when IsGeneration3(dialect) => true,
            _ => false,
        };

    private static SceneRecord Build(
        byte[] data,
        int offset,
        int length,
        int trailingLength,
        int blocks) =>
        new()
        {
            Code = LittleEndian.TagReversed(data, offset),
            Version = LittleEndian.U16(data, offset + 4),
            Offset = offset,
            Length = length,
            ExtraBlocks = blocks,
            Data = data.AsMemory(offset, length),
            TrailingData = data.AsMemory(offset + length, trailingLength),
        };

    private enum SceneDialect
    {
        Other,
        Movie,
        LightsCameraPants,
    }

    /// <summary>
    /// The next inherited serializer chunk required by an LCP root record. The tag stream is flat,
    /// but these chunks are not independent objects: each one is emitted by its owner's base-class
    /// save chain in this exact order.
    /// </summary>
    private enum CompositeStage
    {
        None,
        ItemModel,
        ItemAnimation,
        NpcModel,
        NpcAnimation,
        NpcWalk,
        NpcIdle,
        PcModel,
        PcAnimation,
        PcWalk,
        DoorModel,
        DoorAnimation,
    }
}
