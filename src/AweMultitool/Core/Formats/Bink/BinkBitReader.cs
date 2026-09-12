namespace AweMultitool.Core.Formats.Bink;

/// <summary>
///     A little-endian bit reader over a Bink1 video packet. Bink packs its bitstream least-significant
///     bit first within a little-endian byte order: bit 0 of the first byte is read first, then bit 1, and
///     so on. A read of <c>n</c> bits assembles them with the earliest bit in the least-significant
///     position of the result. This is the same convention as a generic little-endian VLC reader.
/// </summary>
internal sealed class BinkBitReader
{
    private readonly ReadOnlyMemory<byte> _data;

    public BinkBitReader(ReadOnlyMemory<byte> data)
    {
        _data = data;
    }

    /// <summary>The number of bits consumed so far.</summary>
    public long BitPosition { get; private set; }

    /// <summary>The total number of bits available.</summary>
    public long BitLength => (long)_data.Length * 8;

    /// <summary>The number of unread bits.</summary>
    public long BitsRemaining => BitLength - BitPosition;

    /// <summary>Reads a single bit.</summary>
    public int GetBit()
    {
        if (BitPosition >= BitLength)
        {
            throw Truncated(1);
        }

        var position = BitPosition;
        var bit = ReadBitUnchecked(ref position);
        BitPosition = position;
        return bit;
    }

    /// <summary>Reads <paramref name="count" /> bits (0..32), earliest bit in the least-significant position.</summary>
    public uint GetBits(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, "A bit read must be between 0 and 32 bits.");
        }

        if (BitsRemaining < count)
        {
            throw Truncated(count);
        }

        var position = BitPosition;
        var result = ReadBitsUnchecked(ref position, count);
        BitPosition = position;
        return result;
    }

    /// <summary>Reads a signed value: <paramref name="count" /> magnitude bits followed by a sign bit when non-zero.</summary>
    public int GetSignedMarker(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count > 31)
        {
            throw new ArgumentOutOfRangeException(
                nameof(count),
                count,
                "A signed-magnitude read must be between 0 and 31 magnitude bits.");
        }

        if (BitsRemaining < count)
        {
            throw Truncated(count);
        }

        // Work against a local cursor so a missing conditional sign bit leaves this reader unchanged.
        var position = BitPosition;
        var magnitude = (int)ReadBitsUnchecked(ref position, count);
        if (magnitude != 0)
        {
            if (position >= BitLength)
            {
                throw Truncated(count + 1);
            }

            if (ReadBitUnchecked(ref position) != 0)
            {
                magnitude = -magnitude;
            }
        }

        BitPosition = position;
        return magnitude;
    }

    /// <summary>Advances the cursor to the next 32-bit word boundary; Bink realigns after some fields.</summary>
    public void AlignTo32()
    {
        var aligned = (BitPosition + 31) & ~31L;
        if (aligned > BitLength)
        {
            throw new InvalidDataException(
                $"The Bink bitstream ends at bit {BitLength}, before the next 32-bit boundary at bit {aligned}.");
        }

        BitPosition = aligned;
    }

    private int ReadBitUnchecked(ref long position)
    {
        var span = _data.Span;
        var index = checked((int)(position >> 3));
        var bit = (span[index] >> (int)(position & 7)) & 1;
        position++;
        return bit;
    }

    private uint ReadBitsUnchecked(ref long position, int count)
    {
        var span = _data.Span;
        uint result = 0;
        for (var produced = 0; produced < count;)
        {
            var index = checked((int)(position >> 3));
            var offset = (int)(position & 7);
            var take = Math.Min(8 - offset, count - produced);
            var mask = (1u << take) - 1;
            var chunk = ((uint)span[index] >> offset) & mask;
            result |= chunk << produced;
            produced += take;
            position += take;
        }

        return result;
    }

    private InvalidDataException Truncated(int requestedBits)
    {
        return new InvalidDataException(
            $"The Bink bitstream has {BitsRemaining} bits left at bit {BitPosition}, " +
            $"but the next value requires {requestedBits} bits.");
    }
}