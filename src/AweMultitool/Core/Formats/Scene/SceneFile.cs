using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>
///     Reader for the scene files of the five games that have them: <c>.scn</c>, <c>.scn3</c>,
///     <c>.stoo</c>, <c>.sb4</c> and <c>.sb5</c>.
/// </summary>
/// <remarks>
///     <para>Specification and evidence trail: <c>docs/formats/awe-scene-files.md</c>.</para>
///     <para>
///         A scene is a flat stream of serialised C++ objects. Each is a four-character class code stored
///         as a little-endian integer, a <c>u16</c> class version, and a fixed body — no length prefix or
///         directory. Generation 3 adds a <c>SCEN</c> preamble holding the scene's own path in a 256-byte
///         slot and closes the stream with the four-byte <c>DONE</c> sentinel.
///     </para>
///     <para>
///         With no length on any record, <see cref="SceneDocument.BytesConsumed" /> is the format's only
///         integrity signal: every byte before generation 3's <c>DONE</c> sentinel belongs to one record, so
///         a wrong fixed length misses the boundary. That proves the tabled generation-2 walk. Generation 3's
///         fallback can have more than one block allocation that closes, so closure there is necessary but
///         is not proof that the guessed allocation is unique.
///     </para>
///     <para>
///         Nineteen record shapes have field-backed lengths rather than only tabled ones. <c>GRID</c> states
///         its raster extent; the camera carries an optional minigame tile map; <c>MUSC</c>'s word is a
///         512-byte block count rather than a class version; <c>MODL</c>, <c>ANIM</c>, <c>WALK</c>,
///         <c>IDLE</c>, and <c>EVNT</c> carry explicit counts; and ten generation-3 root classes carry two
///         dynamically separated list counts in one of two inherited layouts. Other generation-3 records
///         also grow in whole 512-byte blocks, but their count fields remain unknown. The reader resolves
///         those by requiring the stream to close on a record boundary — which is a search, and is why
///         <see cref="SceneRecord.ExtraBlocks" /> is reported rather than hidden.
///     </para>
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
    ///     Where the camera's tile-map flag sits, whatever the class version. The two
    ///     <i>Employee of the Month</i> cameras are 272 and 274 bytes long and so end before it, which
    ///     is exactly why that game has no minigame tile map.
    /// </summary>
    private const int TileMapFlagOffset = 274;

    /// <summary>The block size the growable generation-3 records step in.</summary>
    private const int BlockSize = 512;

    /// <summary>
    ///     The number of block counts the fallback resolver tries: zero through 39. The cap covers the
    ///     staged corpus while stopping a malformed file from turning the search into a long walk over
    ///     nothing.
    /// </summary>
    private const int MaxBlocks = 40;

    /// <summary>The shortest possible record: a code and its version word.</summary>
    private const int MinRecordLength = 6;

    /// <summary>Whether these bytes open like a scene file.</summary>
    /// <param name="data">The borrowed bytes to identify without retaining or copying them.</param>
    /// <returns>Whether the opening tag sequence identifies a scene.</returns>
    public static bool IsScene(ReadOnlySpan<byte> data)
    {
        return IsScene(new BorrowedBinaryReader(data));
    }

    /// <summary>Checks bounded scene framing without materializing the source.</summary>
    /// <param name="data">The borrowed payload extent.</param>
    /// <returns>Whether its first records identify a scene.</returns>
    private static bool IsScene(BorrowedBinaryReader data)
    {
        if (data.Length < Gen3PreambleLength)
        {
            return data.Length >= MinRecordLength && OpensWith(data, 0, CameraCode);
        }

        return OpensWith(data, 0, CameraCode) ||
               (OpensWith(data, 0, SceneCode) && OpensWith(data, Gen3PreambleLength, CameraCode));
    }

    /// <summary>Reads borrowed bytes, taking what it can when the record stream will not close.</summary>
    /// <param name="data">The existing source array, retained without copying by the returned record views.</param>
    /// <param name="name">The diagnostic name, independent of the embedded dialect path.</param>
    /// <returns>A document whose raw records remain borrowed views over the supplied bytes.</returns>
    /// <exception cref="ArgumentNullException">The source array is null.</exception>
    /// <exception cref="InvalidDataException">The file does not open with a scene or camera record.</exception>
    public static SceneDocument Parse(byte[] data, string name = "scene")
    {
        ArgumentNullException.ThrowIfNull(data);
        return ParseCore(new BorrowedBinaryReader(data), name, data, source: null);
    }

    /// <summary>Parses the same borrowed source bytes while honoring cancellation throughout metadata walking.</summary>
    /// <param name="data">The already observed bytes; returned records retain views over this array.</param>
    /// <param name="name">The source's diagnostic name.</param>
    /// <param name="cancellationToken">Cancels before admission and during parser reads and backtracking.</param>
    /// <returns>The existing complete or partial scene representation without reopening its pathname.</returns>
    /// <exception cref="InvalidDataException">The bytes do not identify a supported scene.</exception>
    /// <exception cref="OperationCanceledException">The caller cancels parsing.</exception>
    public static SceneDocument Parse(byte[] data, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        cancellationToken.ThrowIfCancellationRequested();
        using var input = new MemoryStream(data, writable: false);
        return ParseCore(new BorrowedBinaryReader(input, cancellationToken), name, data, source: null);
    }

    /// <summary>Opens a retained file and reads only scene metadata, leaving record payloads as lazy source ranges.</summary>
    /// <param name="path">The input pathname opened once for all later record reads.</param>
    /// <param name="name">The diagnostic name, or scene when omitted; the embedded path still selects the dialect.</param>
    /// <param name="cancellationToken">Checked before opening, at each bounded read and throughout backtracking.</param>
    /// <returns>A caller-owned document whose disposal retires its retained file after admitted readers close.</returns>
    /// <exception cref="InvalidDataException">The source exceeds the existing integer extent domain or has no scene opening.</exception>
    /// <exception cref="IOException">Opening or reading the source fails.</exception>
    /// <exception cref="OperationCanceledException">The caller cancels parsing.</exception>
    /// <remarks>The parsing cursor closes before return. Parsing failure retires the file without publishing a document.</remarks>
    public static SceneDocument OpenFile(string path, string? name = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return OpenSource(RetainedReadOnlySource.OpenFile(path), name, cancellationToken);
    }

    /// <summary>Takes ownership of an already opened scene source without reopening its pathname.</summary>
    /// <param name="source">The retained source transferred on entry, including canceled or failed parsing.</param>
    /// <param name="name">The diagnostic name, or scene when omitted.</param>
    /// <param name="cancellationToken">Cancellation before cursor admission and throughout metadata parsing.</param>
    /// <returns>A document owning the same opened source after the private parsing cursor closes.</returns>
    /// <exception cref="ArgumentNullException">The transferred source is null.</exception>
    /// <exception cref="InvalidDataException">The source exceeds the integer extent domain or has no scene opening.</exception>
    /// <exception cref="IOException">Reading the retained source fails.</exception>
    /// <exception cref="OperationCanceledException">The caller cancels; the transferred source is retired.</exception>
    internal static SceneDocument OpenSource(RetainedReadOnlySource source, string? name = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (source.Length > int.MaxValue)
                throw new InvalidDataException("A scene source exceeds the supported integer extent.");
            using var range = source.OpenRead(0, source.Length, cancellationToken);
            using var stream = new BufferedStream(range, 16 * 1024);
            return ParseCore(new BorrowedBinaryReader(stream, cancellationToken), name ?? "scene", borrowedBytes: null, source);
        }
        catch
        {
            source.Dispose();
            throw;
        }
    }

    /// <summary>Uses one bounded metadata walk for borrowed arrays and retained files.</summary>
    /// <param name="data">The borrowed random-access reader, relative to the scene's first byte.</param>
    /// <param name="name">The unchanged diagnostic name.</param>
    /// <param name="borrowedBytes">The original byte array for compatible raw views, or null for file ranges.</param>
    /// <param name="source">The file owner transferred to a successfully returned document, or null for borrowed bytes.</param>
    /// <returns>Metadata and source-backed raw ranges with the existing partial-stream and framing semantics.</returns>
    /// <exception cref="InvalidDataException">The payload exceeds the integer extent domain or does not identify a scene.</exception>
    /// <exception cref="OperationCanceledException">The reader's caller cancels.</exception>
    private static SceneDocument ParseCore(BorrowedBinaryReader data, string name, byte[]? borrowedBytes,
        RetainedReadOnlySource? source)
    {
        data.CheckCancellation();
        if (data.Length > int.MaxValue)
            throw new InvalidDataException("A scene source exceeds the supported integer extent.");
        var length = (int)data.Length;
        var generation = ReadGeneration(data, name);
        var start = generation == SceneGeneration.Generation3 ? Gen3PreambleLength : 0;
        var hasTerminator = generation == SceneGeneration.Generation3 && HasDoneTerminator(data, start);
        var end = hasTerminator ? length - DoneLength : length;
        var dialect = generation == SceneGeneration.Generation3
            ? ReadDialect(data)
            : SceneDialect.Other;
        var records = Walk(data, start, end, dialect, borrowedBytes, source, out var hasCompleteRecordStream);
        var consumed = Consumed(records, start);

        // DONE is framing, not a record: it has no version word and must not leak into the object
        // list, but a clean walk that reaches it has consumed the whole file.
        if (hasTerminator && hasCompleteRecordStream && consumed == end)
        {
            consumed = length;
        }

        var selfPath = generation == SceneGeneration.Generation3 ? ReadSelfPath(data) : "";
        data.CheckCancellation();
        return new SceneDocument
        {
            Name = name,
            Generation = generation,
            SelfPath = selfPath,
            Records = records,
            HasTerminator = hasTerminator,
            BytesConsumed = consumed,
            Length = length,
            SourceOwner = source
        };
    }

    /// <summary>
    ///     The known length of one record, or <see langword="null" /> when its class is unknown. Includes
    ///     field-backed variable data such as <c>GRID</c>, <c>CAMR</c>, <c>MUSC</c>, <c>MODL</c>, the
    ///     generation-3 derived chunks, and the two dynamic-root layouts, but excludes fallback-guessed
    ///     blocks.
    /// </summary>
    /// <param name="data">The existing borrowed source bytes.</param>
    /// <param name="offset">The record start relative to the first scene byte.</param>
    /// <returns>The field-backed or tabled length, or null when the record cannot be read.</returns>
    internal static int? BaseLength(ReadOnlySpan<byte> data, int offset)
    {
        var reader = new BorrowedBinaryReader(data);
        return BaseLength(reader, offset, ReadDialect(reader));
    }

    /// <summary>Reads only the fields needed to select one record length.</summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="offset">The proposed record start.</param>
    /// <param name="dialect">The dialect selected by the embedded self path.</param>
    /// <returns>The known base extent, excluding fallback-guessed blocks, or null when unavailable.</returns>
    private static int? BaseLength(
        BorrowedBinaryReader data,
        int offset,
        SceneDialect dialect)
    {
        if (!LittleEndian.IsRangeWithin(offset, MinRecordLength, data.Length))
        {
            return null;
        }

        var code = ReadTag(data, offset);
        var version = ReadU16(data, offset + 4);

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
            _ => SceneRecordTable.Default.SizeOf(code, version)
        };
    }

    /// <summary>
    ///     <c>MUSC</c> carries no class version: the word after its tag is the number of 512-byte blocks
    ///     following the six-byte header.
    /// </summary>
    private static int MusicLength(int blocks)
    {
        return MinRecordLength + (blocks * BlockSize);
    }

    /// <summary><c>MODL</c> stores its 512-byte block count at +10 in both known versions.</summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="offset">The model record start.</param>
    /// <param name="version">The already decoded class version.</param>
    /// <returns>The fixed body plus its declared blocks, or null when the version or count field is unavailable.</returns>
    private static int? ModelLength(BorrowedBinaryReader data, int offset, int version)
    {
        var fixedPart = SceneRecordTable.Default.SizeOf(ModelCode, version);
        if (fixedPart is null)
        {
            return fixedPart;
        }

        if (!LittleEndian.IsRangeWithin((long)offset + ModelBlockCountOffset, 2, data.Length))
        {
            return null;
        }

        var blocks = ReadU16(data, (long)offset + ModelBlockCountOffset);
        return fixedPart.Value + blocks * BlockSize;
    }

    /// <summary>
    ///     Generation-3's dynamic roots store two lists of pairs of 256-byte strings. The second count
    ///     follows the first list, so its own address is data-dependent. The fixed length includes both
    ///     count words and the 550 fixed bytes after list two.
    /// </summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="offset">The root record start.</param>
    /// <param name="firstCountOffset">The first count location relative to the record.</param>
    /// <param name="firstListOffset">The first string-pair list location relative to the record.</param>
    /// <param name="fixedLength">The inherited layout length with both lists empty.</param>
    /// <returns>The exact declared extent, or null for invalid counts or unavailable ranges.</returns>
    private static int? DynamicRootLength(
        BorrowedBinaryReader data,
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

        var firstCount = ReadU16(data, (long)offset + firstCountOffset);
        if (firstCount > short.MaxValue)
        {
            return null;
        }

        var secondCountOffset = (long)offset + firstListOffset +
                                (long)firstCount * BlockSize;
        if (secondCountOffset > int.MaxValue ||
            !LittleEndian.IsRangeWithin(secondCountOffset, sizeof(ushort), data.Length))
        {
            return null;
        }

        var secondCount = ReadU16(data, (int)secondCountOffset);
        if (secondCount > short.MaxValue)
        {
            return null;
        }

        var length = fixedLength +
                     (long)(firstCount + secondCount) * BlockSize;
        return length <= int.MaxValue &&
               LittleEndian.IsRangeWithin(offset, length, data.Length)
            ? (int)length
            : null;
    }

    /// <summary>
    ///     Generation 3 writes <c>ANIM</c>'s schema count in the word after its tag. The first eight
    ///     fields have fixed widths; every later field is a 384-byte string tuple.
    /// </summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="offset">The animation chunk start.</param>
    /// <param name="fields">The declared schema-field count.</param>
    /// <returns>The fixed fields and declared tuples, or null for an unsupported count or range.</returns>
    private static int? AnimationLength(BorrowedBinaryReader data, int offset, int fields)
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
            32,
            384);
    }

    /// <summary>
    ///     Movie and LCP both write an <c>IDLE</c> string-pair count at +8. Movie ends after the list;
    ///     LCP appends a <c>u32</c> and 20-byte string, so its fixed length is 24 bytes larger.
    /// </summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="offset">The idle chunk start.</param>
    /// <param name="fixedLength">The dialect-specific extent excluding string-pair blocks.</param>
    /// <returns>The exact declared extent, or null for invalid counts or unavailable ranges.</returns>
    private static int? IdleLength(BorrowedBinaryReader data, int offset, int fixedLength)
    {
        if (!LittleEndian.IsRangeWithin(
                (long)offset + IdleBlockCountOffset, sizeof(ushort), data.Length))
        {
            return null;
        }

        var blocks = ReadU16(data, (long)offset + IdleBlockCountOffset);
        if (blocks > short.MaxValue)
        {
            return null;
        }

        return SignedCountLength(data, offset, blocks, fixedLength, BlockSize);
    }

    /// <summary>Checks one signed-domain count and its complete fixed-plus-variable extent.</summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="offset">The chunk start.</param>
    /// <param name="count">The decoded count, admitted only in the nonnegative signed-word domain.</param>
    /// <param name="fixedLength">The fixed body extent.</param>
    /// <param name="itemLength">The byte extent of each declared item.</param>
    /// <returns>The exact extent, or null when the count or range is invalid.</returns>
    private static int? SignedCountLength(
        BorrowedBinaryReader data,
        int offset,
        int count,
        int fixedLength,
        int itemLength)
    {
        if (count is < 0 or > short.MaxValue)
        {
            return null;
        }

        var length = fixedLength + (long)count * itemLength;
        return length <= int.MaxValue &&
               LittleEndian.IsRangeWithin(offset, length, data.Length)
            ? (int)length
            : null;
    }

    /// <summary>
    ///     The walk raster: <c>f32 halfExtent</c>, <c>f32 cellSize</c>, <c>f32 origin[3]</c>, then one
    ///     byte per cell over a square of <c>2 * halfExtent</c> a side.
    /// </summary>
    /// <remarks>
    ///     The floats start at +4, not +6: this record carries no version word, and the <c>u16</c> that
    ///     would be one is the low half of the extent. Every generation-2 scene holds exactly two of
    ///     these, and in all 394 the second is the unauthored 40-byte default — an extent of 2, which
    ///     is a four-by-four grid of zeroes.
    /// </remarks>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="offset">The grid record start.</param>
    /// <returns>The header plus square raster extent, or null for an invalid header or extent.</returns>
    private static int? GridLength(BorrowedBinaryReader data, int offset)
    {
        if (!LittleEndian.IsRangeWithin(offset, SceneWalkGrid.HeaderLength, data.Length))
        {
            return null;
        }

        var halfExtent = ReadF32(data, offset + 4);
        if (!float.IsInteger(halfExtent) || halfExtent < 0.5f || halfExtent > 512f)
        {
            return null;
        }

        var side = (int)halfExtent * 2;
        return SceneWalkGrid.HeaderLength + side * side;
    }

    /// <summary>
    ///     The camera: a fixed part whose length is the class version's, then a minigame tile map when
    ///     the flag at <see cref="TileMapFlagOffset" /> says so.
    /// </summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="offset">The camera record start.</param>
    /// <param name="version">The class version selecting the fixed layout.</param>
    /// <returns>The fixed camera plus any declared tile map, or null for unavailable or invalid fields.</returns>
    private static int? CameraLength(BorrowedBinaryReader data, int offset, int version)
    {
        if (SceneRecordTable.Default.CameraBase(version) is not { } fixedPart ||
            !LittleEndian.IsRangeWithin(offset, fixedPart, data.Length))
        {
            return null;
        }

        if (fixedPart < TileMapFlagOffset + 2 ||
            ReadU16(data, (long)offset + TileMapFlagOffset) != 1)
        {
            return fixedPart;
        }

        if (!LittleEndian.IsRangeWithin((long)offset + fixedPart, SceneTileMap.HeaderLength, data.Length))
        {
            return null;
        }

        var width = ReadU16(data, (long)offset + fixedPart);
        var height = ReadU16(data, (long)offset + fixedPart + 2);
        if (width is 0 or > SceneTileMap.MaxSide || height is 0 or > SceneTileMap.MaxSide)
        {
            return null;
        }

        return fixedPart + SceneTileMap.HeaderLength + width * height;
    }

    /// <summary>Identifies the source generation from the same opening tags as the byte-array parser.</summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="name">The unchanged diagnostic name.</param>
    /// <returns>The generation identified by the opening tag.</returns>
    /// <exception cref="InvalidDataException">The opening tag identifies neither a camera nor scene preamble.</exception>
    private static SceneGeneration ReadGeneration(BorrowedBinaryReader data, string name)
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

    /// <summary>Formats an available opening tag for the existing diagnostic.</summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <returns>The reversed four-byte tag, or an empty string when it is unavailable.</returns>
    private static string Describe(BorrowedBinaryReader data)
    {
        return data.Length >= 4 ? ReadTag(data, 0) : "";
    }

    /// <summary>Compares an available four-byte tag without reading adjacent payload.</summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="offset">The tag start relative to the scene payload.</param>
    /// <param name="code">The engine-order class code.</param>
    /// <returns>Whether all four bytes are present and match the code.</returns>
    private static bool OpensWith(BorrowedBinaryReader data, long offset, string code)
    {
        return LittleEndian.IsRangeWithin(offset, 4, data.Length) &&
               string.Equals(ReadTag(data, offset), code, StringComparison.Ordinal);
    }

    /// <summary>Reads the fixed preamble path slot with its original Windows-1252 and NUL rules.</summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <returns>The embedded path, without decoding or retaining any record body.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The recognized scene preamble is truncated before its complete path slot.</exception>
    private static string ReadSelfPath(BorrowedBinaryReader data)
    {
        Span<byte> slot = stackalloc byte[Gen3PreambleLength - 4];
        data.Read(4, slot);
        var end = slot.IndexOf((byte)0);
        return Windows1252.GetString(end < 0 ? slot : slot[..end]);
    }

    /// <summary>Selects the dialect from the embedded path without consulting the diagnostic filename.</summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <returns>The existing Movie, Lights Camera Pants or other layout policy.</returns>
    private static SceneDialect ReadDialect(BorrowedBinaryReader data)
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

    private static bool IsGeneration3(SceneDialect dialect)
    {
        return dialect is SceneDialect.Movie or SceneDialect.LightsCameraPants;
    }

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
                _ => true
            };
        }

        // In LCP these tags are derived suffixes, not independent scene-level objects. Requiring
        // their owner chain prevents a fallback landing inside payload from manufacturing one.
        return code is not (AnimationCode or WalkCode or IdleCode);
    }

    private static string ExpectedCompositeCode(CompositeStage state)
    {
        return state switch
        {
            CompositeStage.ItemModel or CompositeStage.NpcModel or CompositeStage.PcModel or
                CompositeStage.DoorModel => ModelCode,
            CompositeStage.ItemAnimation or CompositeStage.NpcAnimation or
                CompositeStage.PcAnimation or CompositeStage.DoorAnimation => AnimationCode,
            CompositeStage.NpcWalk or CompositeStage.PcWalk => WalkCode,
            CompositeStage.NpcIdle => IdleCode,
            _ => ""
        };
    }

    private static int CompositeTrailingLength(
        SceneDialect dialect,
        CompositeStage state)
    {
        return dialect == SceneDialect.LightsCameraPants && state == CompositeStage.ItemAnimation
            ? ItemTrailerLength
            : 0;
    }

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
                _ => CompositeStage.None
            }
        };
    }

    /// <summary>Checks the physical final tag for generation-3 terminal framing.</summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="start">The first record offset after any preamble.</param>
    /// <returns>Whether the final four bytes are the generation-3 DONE sentinel.</returns>
    private static bool HasDoneTerminator(BorrowedBinaryReader data, int start)
    {
        return start == Gen3PreambleLength && data.Length >= start + DoneLength &&
               OpensWith(data, data.Length - DoneLength, DoneCode);
    }

    /// <summary>Prefers the straight record walk, then tries the existing fallback block resolver.</summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="start">The first record offset, after any preamble.</param>
    /// <param name="end">The record-stream boundary, excluding any DONE sentinel.</param>
    /// <param name="dialect">The embedded path-selected layout policy.</param>
    /// <param name="borrowedBytes">The original array retained by compatible raw views, or null.</param>
    /// <param name="source">The retained file supplying lazy raw ranges, or null.</param>
    /// <param name="isComplete">Whether the chosen walk reaches the boundary with no unfinished owner chain.</param>
    /// <returns>The complete straight or resolved walk, otherwise the original partial straight walk.</returns>
    /// <remarks>The search order and partial-result preference remain identical for bytes and files.</remarks>
    private static List<SceneRecord> Walk(
        BorrowedBinaryReader data,
        int start,
        int end,
        SceneDialect dialect,
        byte[]? borrowedBytes,
        RetainedReadOnlySource? source,
        out bool isComplete)
    {
        var straight = Read(
            data,
            start,
            end,
            false,
            dialect,
            borrowedBytes,
            source,
            out var straightIsComplete);
        if (straightIsComplete)
        {
            isComplete = true;
            return straight;
        }

        data.CheckCancellation();
        var resolved = Read(
            data,
            start,
            end,
            true,
            dialect,
            borrowedBytes,
            source,
            out var resolvedIsComplete);
        isComplete = resolvedIsComplete;
        return resolvedIsComplete ? resolved : straight;
    }

    private static int Consumed(List<SceneRecord> records, int start)
    {
        return records.Count > 0
            ? records[^1].Offset + records[^1].Length + records[^1].TrailingLength
            : start;
    }

    /// <summary>
    ///     Reads records from <paramref name="start" />, backtracking over block counts when asked.
    /// </summary>
    /// <remarks>
    ///     Written as an explicit stack rather than recursion: a large scene holds thousands of records
    ///     and the search would otherwise be thousands of frames deep. <c>exhausted</c> remembers the
    ///     offsets already proven to lead nowhere, which is what keeps the search linear instead of
    ///     exponential.
    /// </remarks>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="start">The first record offset.</param>
    /// <param name="end">The record boundary excluding terminal framing.</param>
    /// <param name="resolveBlocks">Whether fallback block counts may be explored.</param>
    /// <param name="dialect">The embedded path-selected layout policy.</param>
    /// <param name="borrowedBytes">The original array retained by compatible raw views, or null.</param>
    /// <param name="source">The retained file supplying lazy raw ranges, or null.</param>
    /// <param name="isComplete">Whether the final offset and owner-chain state both close.</param>
    /// <returns>The current record chain in its original file order.</returns>
    /// <exception cref="OperationCanceledException">The borrowed reader observes caller cancellation.</exception>
    private static List<SceneRecord> Read(
        BorrowedBinaryReader data,
        int start,
        int end,
        bool resolveBlocks,
        SceneDialect dialect,
        byte[]? borrowedBytes,
        RetainedReadOnlySource? source,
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
            data.CheckCancellation();
            var canRead = LittleEndian.IsRangeWithin(offset, MinRecordLength, end);
            var code = canRead ? ReadTag(data, offset) : "";
            var version = canRead ? ReadU16(data, offset + 4) : 0;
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
                records.Add(Build(borrowedBytes, source, code, version, offset, length, trailingLength, block));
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
    ///     The record length at <paramref name="offset" /> for the first block count from
    ///     <paramref name="block" /> that both fits inside the file and lands somewhere not already
    ///     proven dead, or 0 when none does.
    /// </summary>
    /// <remarks>
    ///     Skipping the dead landings here rather than at the call site is what makes the search
    ///     complete: a record whose first block count leads nowhere still has its longer readings tried,
    ///     where returning the first fitting length would abandon the whole offset on one bad landing.
    /// </remarks>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="offset">The current record start.</param>
    /// <param name="end">The record-stream boundary excluding DONE.</param>
    /// <param name="block">The next candidate block count, advanced as exhausted landings are skipped.</param>
    /// <param name="limit">The exclusive fallback block-count limit.</param>
    /// <param name="trailingLength">Untagged bytes required after the tagged chunk.</param>
    /// <param name="nextState">The owner-chain state required at the candidate landing.</param>
    /// <param name="exhausted">Offset and state pairs already proven to have no valid continuation.</param>
    /// <param name="dialect">The embedded path-selected layout policy.</param>
    /// <returns>The first viable candidate extent, or zero when all admitted candidates are exhausted.</returns>
    /// <exception cref="OperationCanceledException">The borrowed reader observes caller cancellation.</exception>
    private static int Extend(
        BorrowedBinaryReader data,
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
        var code = ReadTag(data, offset);
        var version = ReadU16(data, offset + 4);
        if (HasExactBlockCount(code, version, dialect))
        {
            limit = 1;
        }

        for (; block < limit; block++)
        {
            data.CheckCancellation();
            var candidateLength = baseLength + (long)block * BlockSize;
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
        SceneDialect dialect)
    {
        return code switch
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
            _ => false
        };
    }

    /// <summary>Builds metadata with a borrowed array view or a lazy retained file range, without payload copying.</summary>
    /// <param name="borrowedBytes">The original array, present only for the byte-array entry point.</param>
    /// <param name="source">The retained file owner, present only for the file entry point.</param>
    /// <param name="code">The already decoded engine-order class code.</param>
    /// <param name="version">The already decoded class version or count word.</param>
    /// <param name="offset">The tagged record start.</param>
    /// <param name="length">The tagged record extent.</param>
    /// <param name="trailingLength">The separate untagged trailer extent.</param>
    /// <param name="blocks">The selected fallback block count.</param>
    /// <returns>A record preserving its original tagged and trailing byte boundaries.</returns>
    private static SceneRecord Build(
        byte[]? borrowedBytes,
        RetainedReadOnlySource? source,
        string code,
        int version,
        int offset,
        int length,
        int trailingLength,
        int blocks)
    {
        if (source is not null)
            return SceneRecord.FromSource(source, code, version, offset, length, blocks, trailingLength);
        return new SceneRecord
        {
            Code = code,
            Version = version,
            Offset = offset,
            Length = length,
            ExtraBlocks = blocks,
            Data = borrowedBytes!.AsMemory(offset, length),
            TrailingData = borrowedBytes!.AsMemory(offset + length, trailingLength)
        };
    }

    /// <summary>Reads one little-endian word with a fixed two-byte metadata buffer.</summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="offset">The word start relative to the scene payload.</param>
    /// <returns>The unsigned word without retaining surrounding record data.</returns>
    private static ushort ReadU16(BorrowedBinaryReader data, long offset)
    {
        Span<byte> bytes = stackalloc byte[sizeof(ushort)];
        data.Read(offset, bytes);
        return LittleEndian.U16(bytes, 0);
    }

    /// <summary>Reads one little-endian float with a fixed four-byte metadata buffer.</summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="offset">The float start relative to the scene payload.</param>
    /// <returns>The decoded IEEE floating-point value.</returns>
    private static float ReadF32(BorrowedBinaryReader data, long offset)
    {
        Span<byte> bytes = stackalloc byte[sizeof(float)];
        data.Read(offset, bytes);
        return LittleEndian.F32(bytes, 0);
    }

    /// <summary>Reads one reversed engine tag with a fixed four-byte metadata buffer.</summary>
    /// <param name="data">The bounded borrowed source reader.</param>
    /// <param name="offset">The tag start relative to the scene payload.</param>
    /// <returns>The engine-order class code, with the byte parser's original character interpretation.</returns>
    private static string ReadTag(BorrowedBinaryReader data, long offset)
    {
        Span<byte> bytes = stackalloc byte[4];
        data.Read(offset, bytes);
        return LittleEndian.TagReversed(bytes, 0);
    }

    private enum SceneDialect
    {
        Other,
        Movie,
        LightsCameraPants
    }

    /// <summary>
    ///     The next inherited serializer chunk required by an LCP root record. The tag stream is flat,
    ///     but these chunks are not independent objects: each one is emitted by its owner's base-class
    ///     save chain in this exact order.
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
        DoorAnimation
    }
}
