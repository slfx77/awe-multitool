using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>
/// One layer of a room: the <c>2DOB</c> record, which names a piece of art and says where it goes.
/// </summary>
/// <remarks>
/// <para>
/// This is the record a viewer is built on. A generation-2 body carries a bare canvas name resolved
/// inside the <c>Sceneart</c> container beside its scene; a generation-3 body carries a path
/// relative to the install, e.g. <c>Scenes\SBHouse\Backgrounds\Hlane01.tga</c>. Both then place it
/// with a screen position and a depth.
/// </para>
/// <para>
/// The class grew between the generations but the shape did not: a fixed name slot followed by the
/// three floats. Generation 2 gives the name 32 bytes and generation 3 gives it 256, which is the
/// whole of the difference between the two sets of offsets below.
/// </para>
/// <para>
/// The offsets are measured, not guessed. Reading <c>X</c> and <c>Y</c> at the generation-2
/// positions for all 531 bodies in <i>Battle for Bikini Bottom</i>'s 115 scenes and checking each
/// against its own room's real dimensions — taken from the largest canvas in the sibling container
/// — puts every one of them inside that room, give or take the 23 pixels by which one cutout hangs
/// off the left edge. A wrong offset does not produce that.
/// </para>
/// </remarks>
public sealed class SceneBody
{
    /// <summary>The class code a body record carries.</summary>
    public const string Code = "2DOB";

    /// <summary>
    /// The first class version with the long layout. Generation 2 stops at 26 and generation 3
    /// starts at 31, so nothing sits between them to be ambiguous about.
    /// </summary>
    private const int FirstLongVersion = 31;

    private const int ShortPositionOffset = 38;
    private const int LongPositionOffset = 526;

    private SceneBody(SceneRecord record, string art, float x, float y, float depth)
    {
        Record = record;
        Art = art;
        X = x;
        Y = y;
        Depth = depth;
    }

    /// <summary>The record this was read from.</summary>
    public SceneRecord Record { get; }

    /// <summary>
    /// The art this layer draws: a canvas name in generation 2, a path below the install in
    /// generation 3.
    /// </summary>
    public string Art { get; }

    public float X { get; }

    public float Y { get; }

    /// <summary>
    /// The layer's depth. Small signed round numbers in generation 2 and larger ones in generation
    /// 3, more negative meaning further back — this is what a compositor sorts on, because record
    /// order is not draw order.
    /// </summary>
    public float Depth { get; }

    /// <summary>Whether the art is named as a path rather than as a canvas in a container.</summary>
    public bool IsPath => Art.Contains('\\', StringComparison.Ordinal) ||
                          Art.Contains('/', StringComparison.Ordinal);

    /// <summary>
    /// Reads a body record, or returns <see langword="null"/> when the record is not one or is too
    /// short for its own layout.
    /// </summary>
    public static SceneBody? TryParse(SceneRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (!string.Equals(record.Code, Code, StringComparison.Ordinal))
        {
            return null;
        }

        var data = record.Data.Span;
        var position = record.Version >= FirstLongVersion ? LongPositionOffset : ShortPositionOffset;
        if (!LittleEndian.IsRangeWithin(position, 12, data.Length))
        {
            return null;
        }

        return new SceneBody(
            record,
            record.Name,
            LittleEndian.F32(data, position),
            LittleEndian.F32(data, position + 4),
            LittleEndian.F32(data, position + 8));
    }

    /// <summary>Every body in a scene, back to front, with file order breaking a tie.</summary>
    /// <remarks>
    /// Sorting on depth rather than on Y is the correction that makes a composite come out right:
    /// only 3 of the 28 <i>Battle for Bikini Bottom</i> scenes holding three or more bodies are
    /// monotonic in Y, so a Y sort would stack two thirds of the game's rooms wrongly.
    /// </remarks>
    public static IReadOnlyList<SceneBody> InDrawOrder(SceneDocument scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return [.. scene.OfCode(Code)
            .Select(TryParse)
            .OfType<SceneBody>()
            .OrderBy(body => body.Depth)
            .ThenBy(body => body.Record.Offset)];
    }
}
