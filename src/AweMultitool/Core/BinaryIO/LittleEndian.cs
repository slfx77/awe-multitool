using System.Buffers.Binary;

namespace AweMultitool.Core.BinaryIO;

/// <summary>
///     Offset-addressed little-endian reads over a span.
/// </summary>
/// <remarks>
///     <para>
///         The mirror of <see cref="BigEndian" />, and the two together mark the seam in AWE's history.
///         Everything inside an Open Media Toolkit container is big-endian, inherited from OMT's Macintosh
///         origin; every format AWE wrote after they dropped the container — the scene files, the script
///         tables, the generation-4 entity files — is little-endian, because by then only the PC was left.
///     </para>
///     <para>
///         <see cref="Tag" /> is the reason this is a class rather than a handful of inline
///         <see cref="BinaryPrimitives" /> calls. Those later formats store four-character codes as
///         little-endian integers, so they appear reversed on disc: the bytes <c>RMAC</c> are the code
///         <c>CAMR</c>, <c>DIRG</c> is <c>GRID</c> and <c>NECS</c> is <c>SCEN</c>. Reversing at every call
///         site is where mistaking one for the other comes from, so it happens once, here.
///     </para>
/// </remarks>
internal static class LittleEndian
{
    public static ushort U16(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
    }

    public static short I16(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadInt16LittleEndian(data[offset..]);
    }

    public static uint U32(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
    }

    public static int I32(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
    }

    public static ulong U64(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadUInt64LittleEndian(data[offset..]);
    }

    public static float F32(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadSingleLittleEndian(data[offset..]);
    }

    /// <summary>Reads four bytes as an ASCII string, in the order they appear on disc.</summary>
    public static string Tag(ReadOnlySpan<byte> data, int offset)
    {
        Span<char> chars = stackalloc char[4];
        for (var i = 0; i < 4; i++)
        {
            chars[i] = (char)data[offset + i];
        }

        return new string(chars);
    }

    /// <summary>
    ///     Reads a four-character code stored as a little-endian integer, returning it the way it was
    ///     written in the source: the bytes <c>DIRG</c> yield <c>GRID</c>.
    /// </summary>
    public static string TagReversed(ReadOnlySpan<byte> data, int offset)
    {
        Span<char> chars = stackalloc char[4];
        for (var i = 0; i < 4; i++)
        {
            chars[3 - i] = (char)data[offset + i];
        }

        return new string(chars);
    }

    /// <summary>Compares four bytes against an ASCII type code without allocating.</summary>
    public static bool TagEquals(ReadOnlySpan<byte> data, int offset, string tag)
    {
        return BigEndian.TagEquals(data, offset, tag);
    }

    /// <summary>
    ///     True when <paramref name="length" /> bytes starting at <paramref name="offset" /> lie inside
    ///     <paramref name="available" />, without overflowing.
    /// </summary>
    /// <remarks>
    ///     Forwards to <see cref="BigEndian.IsRangeWithin" />: a range check has no byte order, and
    ///     duplicating it would leave two copies to drift. It is repeated here so a little-endian reader
    ///     never has to name <see cref="BigEndian" /> in the middle of its bounds guard, where it reads
    ///     like a mistake.
    /// </remarks>
    public static bool IsRangeWithin(long offset, long length, long available)
    {
        return BigEndian.IsRangeWithin(offset, length, available);
    }
}