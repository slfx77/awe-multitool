using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>
///     One layer of a room: the <c>2DOB</c> record, which names a piece of art and says where it goes.
/// </summary>
/// <remarks>
///     <para>
///         This is the record a viewer is built on. A generation-2 body carries a bare canvas name resolved
///         inside the <c>Sceneart</c> container beside its scene; a generation-3 body carries a path
///         relative to the install, e.g. <c>Scenes\SBHouse\Backgrounds\Hlane01.tga</c>. Both then place it
///         with a screen position and a depth.
///     </para>
///     <para>
///         The class grew between the generations but the shape did not: a fixed name slot followed by the
///         three floats. Generation 2 gives the name 32 bytes and generation 3 gives it 256, which is the
///         whole of the difference between the two sets of offsets below.
///     </para>
///     <para>
///         The offsets are measured, not guessed. Reading <c>X</c> and <c>Y</c> at the generation-2
///         positions for all 531 bodies in <i>Battle for Bikini Bottom</i>'s 115 scenes and checking each
///         against its own room's real dimensions — taken from the largest canvas in the sibling container
///         — puts every one of them inside that room, give or take the 23 pixels by which one cutout hangs
///         off the left edge. A wrong offset does not produce that.
///     </para>
/// </remarks>
public sealed class SceneBody
{
    /// <summary>The class code a body record carries.</summary>
    public const string Code = "2DOB";

    /// <summary>
    ///     The first class version with the long layout. Generation 2 stops at 26 and generation 3
    ///     starts at 31, so nothing sits between them to be ambiguous about.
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
    ///     The art this layer draws: a canvas name in generation 2, a path below the install in
    ///     generation 3.
    /// </summary>
    public string Art { get; }

    public float X { get; }

    public float Y { get; }

    /// <summary>
    ///     The layer's depth. Small signed round numbers in generation 2 and larger ones in generation
    ///     3, more negative meaning further back — this is what a compositor sorts on, because record
    ///     order is not draw order.
    /// </summary>
    public float Depth { get; }

    /// <summary>Whether the art is named as a path rather than as a canvas in a container.</summary>
    public bool IsPath => Art.Contains('\\', StringComparison.Ordinal) ||
                          Art.Contains('/', StringComparison.Ordinal);

    /// <summary>
    ///     Reads a body record, or returns <see langword="null" /> when the record is not one or is too
    ///     short for its own layout.
    /// </summary>
    /// <param name="record">The tagged body occurrence whose name and position fields are borrowed.</param>
    /// <returns>The decoded body, or null for another class or an incomplete layout.</returns>
    public static SceneBody? TryParse(SceneRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (!string.Equals(record.Code, Code, StringComparison.Ordinal))
        {
            return null;
        }

        using var stream = record.OpenDataRead();
        var reader = new BorrowedBinaryReader(stream);
        var position = record.Version >= FirstLongVersion ? LongPositionOffset : ShortPositionOffset;
        if (!LittleEndian.IsRangeWithin(position, 12, reader.Length))
        {
            return null;
        }

        Span<byte> coordinates = stackalloc byte[12];
        reader.Read(position, coordinates);
        return new SceneBody(
            record,
            SceneRecord.ReadName(reader),
            LittleEndian.F32(coordinates, 0),
            LittleEndian.F32(coordinates, 4),
            LittleEndian.F32(coordinates, 8));
    }

    /// <summary>Every body in a scene, back to front, with file order breaking a tie.</summary>
    /// <remarks>
    ///     <para>
    ///         Sorting on depth rather than on Y is the first correction that makes a composite come out
    ///         right: only 3 of the 28 <i>Battle for Bikini Bottom</i> scenes holding three or more bodies
    ///         are monotonic in Y, so a Y sort would stack two thirds of the game's rooms wrongly.
    ///     </para>
    ///     <para>
    ///         The second is which way the key runs, and it runs <b>ascending</b>: a larger depth is nearer
    ///         the camera. Generation 3 proves it physically rather than by inference. A room in the Movie
    ///         stacks <c>Elements\Skies\Backgrounds\sky05.jpg</c> at −10000, the scene's own backdrop at
    ///         −5000, a light beam at −500 and drifting swamp gas at +2000 — and a sky cannot be anything
    ///         but the backmost thing in a room. Composited the other way, the sky is drawn last and buries
    ///         the entire scene.
    ///     </para>
    ///     <para>
    ///         Two things in generation 2 look like evidence for the opposite and are not. <c>bcbg01</c>'s
    ///         dance floor holds twelve <c>square01</c>–<c>square12</c> at depth 50 and twelve
    ///         <c>over01</c>–<c>over12</c> at 35 on the same coordinates, but <c>over</c> there is the lit
    ///         state shown when the player is stood over a tile, not a z-order. And the <c>cut*</c> slices
    ///         are named for being cut out of the backdrop, not for being in front of it.
    ///     </para>
    /// </remarks>
    public static IReadOnlyList<SceneBody> InDrawOrder(SceneDocument scene)
    {
        return InDrawOrder(scene, SceneDepthOrder.LargestInFront);
    }

    /// <summary>Every body in a scene, back to front, reading the depth key the given way.</summary>
    public static IReadOnlyList<SceneBody> InDrawOrder(SceneDocument scene, SceneDepthOrder order)
    {
        ArgumentNullException.ThrowIfNull(scene);

        var bodies = scene.OfCode(Code).Select(TryParse).OfType<SceneBody>();

        // Back to front either way; only which end of the key counts as the back changes.
        return order == SceneDepthOrder.LargestInFront
            ? [.. bodies.OrderBy(body => body.Depth).ThenBy(body => body.Record.Offset)]
            : [.. bodies.OrderByDescending(body => body.Depth).ThenBy(body => body.Record.Offset)];
    }
}
