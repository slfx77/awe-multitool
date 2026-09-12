using System.Buffers.Binary;

namespace AweMultitool.Core.BinaryIO;

/// <summary>
///     Offset-addressed big-endian reads over a span.
/// </summary>
/// <remarks>
///     Every container in this game is big-endian, inherited from Open Media Toolkit's Macintosh origin.
///     Reading a whole word and reversing it is not equivalent to reading each field big-endian: reversing
///     a 4-byte word restores a <c>u32</c> but swaps the two <c>u16</c>s packed inside it. Read field by
///     field through these helpers instead.
/// </remarks>
internal static class BigEndian
{
    public static ushort U16(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);
    }

    public static short I16(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadInt16BigEndian(data[offset..]);
    }

    public static uint U32(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);
    }

    public static int I32(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadInt32BigEndian(data[offset..]);
    }

    public static float F32(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadSingleBigEndian(data[offset..]);
    }

    /// <summary>Reads a four-character type code as an ASCII string.</summary>
    public static string Tag(ReadOnlySpan<byte> data, int offset)
    {
        Span<char> chars = stackalloc char[4];
        for (var i = 0; i < 4; i++)
        {
            chars[i] = (char)data[offset + i];
        }

        return new string(chars);
    }

    /// <summary>Compares four bytes against an ASCII type code without allocating.</summary>
    public static bool TagEquals(ReadOnlySpan<byte> data, int offset, string tag)
    {
        if (offset < 0 || offset + 4 > data.Length)
        {
            return false;
        }

        for (var i = 0; i < 4; i++)
        {
            if (data[offset + i] != (byte)tag[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     True when <paramref name="length" /> bytes starting at <paramref name="offset" /> lie inside
    ///     <paramref name="available" />, without overflowing.
    /// </summary>
    public static bool IsRangeWithin(long offset, long length, long available)
    {
        return offset >= 0 && length >= 0 && offset <= available && length <= available - offset;
    }
}