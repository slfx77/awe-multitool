using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>One serialised object in a scene's record stream.</summary>
public sealed class SceneRecord
{
    /// <summary>Where a record's inline name begins: straight after the code and version word.</summary>
    internal const int NameSlot = 6;

    /// <summary>
    ///     The widest name slot in the corpus: 32 bytes in generation 2 and 256 in generation 3, which
    ///     is where a body's texture path goes.
    /// </summary>
    private const int MaxNameSlot = 256;

    /// <summary>
    ///     The class code as the engine names it, e.g. <c>2DOB</c> or <c>GRID</c>.
    /// </summary>
    /// <remarks>
    ///     Stored as a little-endian integer, so on disc it reads backwards: <c>BOD2</c> and
    ///     <c>DIRG</c>. <see cref="LittleEndian.TagReversed" /> turns it back the right way round once,
    ///     here, so nothing downstream has to remember which way it is looking at.
    /// </remarks>
    public required string Code { get; init; }

    /// <summary>
    ///     The <c>u16</c> after the code. A class version for most records — <c>2DOB</c> is 17 in
    ///     <i>Employee of the Month</i> and 40 in <i>Lights, Camera, Pants!</i> — but see
    ///     <see cref="SceneRecordTable" /> for the classes that carry no version at all and whose word
    ///     is something else entirely.
    /// </summary>
    public required int Version { get; init; }

    /// <summary>Byte offset of the record's code within the file.</summary>
    public required int Offset { get; init; }

    /// <summary>The record's total length, including its code and version word.</summary>
    public required int Length { get; init; }

    /// <summary>
    ///     How many 512-byte blocks the record carries beyond its tabled size, which is zero for all
    ///     but a handful of generation-3 records. See <see cref="SceneFile" /> on how it is resolved.
    /// </summary>
    public required int ExtraBlocks { get; init; }

    /// <summary>The record's bytes, code and version word included.</summary>
    public required ReadOnlyMemory<byte> Data { get; init; }

    /// <summary>
    ///     Untagged bytes consumed by the most-derived serializer after this tagged chunk. Currently
    ///     only LCP's ITEM/INVI trailer uses it; <see cref="Length" /> and <see cref="Data" /> continue to
    ///     describe the tagged record itself.
    /// </summary>
    public ReadOnlyMemory<byte> TrailingData { get; init; }

    /// <summary>The number of bytes in <see cref="TrailingData" />.</summary>
    public int TrailingLength => TrailingData.Length;

    /// <summary>
    ///     The NUL-terminated string in the slot after the version word, or an empty string when the
    ///     slot holds nothing. This is what a <c>2DOB</c> names its art with.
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
}