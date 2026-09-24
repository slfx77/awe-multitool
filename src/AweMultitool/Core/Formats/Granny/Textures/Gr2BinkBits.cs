// Copyright (c) 2026 Stitchuuuu <stitchuuuu@icloud.com>
// SPDX-License-Identifier: MIT
using System.Buffers.Binary;

namespace AweMultitool.Core.Formats.Granny.Textures;

/// <summary>Reads the bounded little-endian raw-bit stream of one Granny Bink plane.</summary>
internal sealed class Gr2BinkBits(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
{
    private int _position;
    private uint _bits;
    private int _remaining;

    /// <summary>Consumes up to sixteen low-order bits without crossing the declared raw stream.</summary>
    /// <param name="count">Number of bits, from zero through sixteen.</param>
    /// <returns>The unsigned field as a nonnegative integer.</returns>
    /// <exception cref="InvalidDataException">The raw stream ends before the requested field.</exception>
    internal int Get(int count)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if ((uint)count > 16) throw new ArgumentOutOfRangeException(nameof(count));
        var mask = (1u << count) - 1;
        if (_remaining >= count)
        {
            var result = _bits & mask;
            _bits >>= count;
            _remaining -= count;
            return (int)result;
        }
        if (data.Length - _position < sizeof(uint))
            throw new InvalidDataException("Granny Bink raw-bit stream is truncated.");
        var next = BinaryPrimitives.ReadUInt32LittleEndian(data.Span[_position..]);
        _position += sizeof(uint);
        var merged = (_bits | next << _remaining) & mask;
        _bits = next >> (count - _remaining);
        _remaining += 32 - count;
        return (int)merged;
    }
}
