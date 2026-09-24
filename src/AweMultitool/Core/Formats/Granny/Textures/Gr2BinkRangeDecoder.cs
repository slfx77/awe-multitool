// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Stitchuuuu <stitchuuuu@icloud.com>
// Derived from granny-ro-js/src/igc-arith.js, revision 955189e060bf38270cbc3ea8cba610e98c7f62dc.
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using System.Buffers.Binary;

namespace AweMultitool.Core.Formats.Granny.Textures;

/// <summary>Reads bounded little-endian arithmetic input using the original Granny Bink 31-bit interval.</summary>
/// <remarks>The caller retains immutable input for the decoder lifetime. Instances are sequential and must be
/// discarded after cancellation or malformed input. Stored words must be complete. One zero word supplies terminal
/// arithmetic lookahead without reading the following raw stream; additional lookahead is rejected.</remarks>
internal sealed class Gr2BinkRangeDecoder : IGr2BinkRangeDecoder
{
    private const uint Mask31 = 0x7fff_ffff;
    private readonly ReadOnlyMemory<byte> _encoded;
    private int _position;
    private uint _accumulator;
    private int _bitsLeft;
    private uint _high = Mask31;
    private uint _low;
    private uint _target;
    private bool _terminalLookaheadRead;

    /// <summary>The sixteen reversed four-bit values used for the stored least-significant-bit-first stream.</summary>
    private static ReadOnlySpan<byte> ReversedNibbles => [0, 8, 4, 12, 2, 10, 6, 14, 1, 9, 5, 13, 3, 11, 7, 15];

    /// <summary>Initializes the 31-bit target from one complete stored word and retains its remaining high bit.</summary>
    /// <param name="encoded">The exact arithmetic payload, retained without copying.</param>
    /// <param name="cancellationToken">Cancellation checked before initialization and during every arithmetic operation.</param>
    /// <exception cref="InvalidDataException">The payload has fewer than four bytes.</exception>
    /// <exception cref="OperationCanceledException">Initialization was canceled.</exception>
    internal Gr2BinkRangeDecoder(ReadOnlyMemory<byte> encoded, CancellationToken cancellationToken)
    {
        _encoded = encoded;
        CancellationToken = cancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        var word = ReadWord();
        _accumulator = word >> 31;
        _bitsLeft = 1;
        uint reversed = 0;
        for (var shift = 0; shift < 32; shift += 4)
            reversed = (reversed << 4) | ReversedNibbles[(int)((word >> shift) & 15)];
        _target = reversed >> 1;
    }

    /// <summary>The source operation token shared with adaptive model work.</summary>
    internal CancellationToken CancellationToken { get; }

    /// <summary>Checks cancellation associated with this arithmetic source and its consumers.</summary>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    public void ThrowIfCancellationRequested() => CancellationToken.ThrowIfCancellationRequested();

    /// <summary>Returns the cumulative-frequency offset containing the current encoded target without consuming it.</summary>
    /// <param name="scale">The positive total frequency.</param>
    /// <returns>An offset in the inclusive range zero through scale minus one.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The scale is not positive.</exception>
    /// <exception cref="InvalidDataException">The arithmetic interval or target is inconsistent.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    public int Get(int scale)
    {
        CancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);
        ValidateInterval();
        var range = (ulong)_high - _low + 1;
        var normalized = (ulong)_target - _low + 1;
        var offset = (normalized * (uint)scale - 1) / range;
        return (int)Math.Min(offset, (ulong)(scale - 1));
    }

    /// <summary>Narrows to one admitted cumulative interval and restores the 31-bit coding range.</summary>
    /// <param name="low">The nonnegative cumulative frequency below the selected symbol.</param>
    /// <param name="count">The selected symbol's positive frequency.</param>
    /// <param name="scale">The positive original total frequency.</param>
    /// <exception cref="ArgumentOutOfRangeException">The requested interval lies outside the supplied frequency total.</exception>
    /// <exception cref="InvalidDataException">The target is outside the requested interval or input ends during normalization.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    public void Remove(int low, int count, int scale)
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (scale <= 0 || low < 0 || count <= 0 || (long)low + count > scale)
            throw new ArgumentOutOfRangeException(nameof(count), "The arithmetic interval must be positive and within its scale.");
        ValidateInterval();
        var range = (ulong)_high - _low + 1;
        var lowOffset = range * (uint)low / (uint)scale;
        var highOffset = range * ((ulong)(uint)low + (uint)count) / (uint)scale;
        if (highOffset <= lowOffset)
            throw new InvalidDataException("The Granny Bink arithmetic interval has no representable values.");
        var nextLow = (ulong)_low + lowOffset;
        var nextHigh = (ulong)_low + highOffset - 1;
        if (_target < nextLow || _target > nextHigh || nextHigh > Mask31)
            throw new InvalidDataException("The Granny Bink arithmetic target lies outside its selected interval.");
        _low = (uint)nextLow;
        _high = (uint)nextHigh;
        Normalize();
        ValidateInterval();
    }

    /// <summary>Reads and removes a uniformly distributed value using the supplied positive scale.</summary>
    /// <param name="scale">The exclusive upper bound of the decoded value.</param>
    /// <returns>The decoded value in zero through scale minus one.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The scale is not positive.</exception>
    /// <exception cref="InvalidDataException">The interval is invalid or required stored input is missing.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    public int GetValue(int scale)
    {
        var value = Get(scale);
        Remove(value, 1, scale);
        return value;
    }

    /// <summary>Rejects an empty, oversized or inconsistent current interval before integer arithmetic.</summary>
    /// <exception cref="InvalidDataException">The stored state is not a valid 31-bit coding interval.</exception>
    private void ValidateInterval()
    {
        if (_high > Mask31 || _low > _high || _target < _low || _target > _high)
            throw new InvalidDataException("The Granny Bink arithmetic state is inconsistent.");
    }

    /// <summary>Reads a complete stored word or the single zero word allowed for terminal arithmetic lookahead.</summary>
    /// <returns>The next stored word, or zero for the sole terminal refill.</returns>
    /// <exception cref="InvalidDataException">The initial word is missing, a stored word is partial, or terminal lookahead is exhausted.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    private uint ReadWord()
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (_position > _encoded.Length - sizeof(uint))
        {
            if (_position != 0 && _position == _encoded.Length && !_terminalLookaheadRead)
            {
                _terminalLookaheadRead = true;
                return 0;
            }
            throw new InvalidDataException(
                $"The Granny Bink arithmetic stream cannot refill at byte {_position} of {_encoded.Length}; " +
                "stored words must be complete and terminal lookahead is limited to one word.");
        }
        var value = BinaryPrimitives.ReadUInt32LittleEndian(_encoded.Span.Slice(_position, sizeof(uint)));
        _position += sizeof(uint);
        return value;
    }

    /// <summary>Pulls one, four or eight reversed bits from complete stored words and the bounded terminal lookahead.</summary>
    /// <param name="count">One of the internal normalization widths: one, four or eight.</param>
    /// <returns>The requested bits in arithmetic target order.</returns>
    /// <exception cref="InvalidDataException">A stored word is partial or the single terminal refill is exhausted.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    private uint PullBits(int count)
    {
        CancellationToken.ThrowIfCancellationRequested();
        uint raw;
        if (_bitsLeft < count)
        {
            var refill = ReadWord();
            var combined = _bitsLeft == 0 ? refill : (refill << _bitsLeft) | _accumulator;
            _accumulator = refill >> (count - _bitsLeft);
            _bitsLeft += 32 - count;
            raw = combined & ((1u << count) - 1);
        }
        else
        {
            raw = _accumulator & ((1u << count) - 1);
            _accumulator >>= count;
            _bitsLeft -= count;
        }
        return count switch
        {
            8 => ((uint)ReversedNibbles[(int)(raw & 15)] << 4) | ReversedNibbles[(int)(raw >> 4)],
            4 => ReversedNibbles[(int)raw],
            _ => raw
        };
    }

    /// <summary>Consumes common leading bits followed by underflow carries, preserving the sequential byte/nibble/bit transitions.</summary>
    /// <exception cref="InvalidDataException">The stored input ends during normalization.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    private void Normalize()
    {
        var high = _high;
        var low = _low;
        var target = _target;
        var difference = low ^ high;
        if ((difference & 0x4000_0000) == 0)
        {
            if ((difference & 0x7f80_0000) == 0)
            {
                do
                {
                    high = ((high << 8) | 255) & Mask31;
                    low = (low << 8) & Mask31;
                    target = ((target << 8) | PullBits(8)) & Mask31;
                    difference = low ^ high;
                } while ((difference & 0x7f80_0000) == 0);
            }
            if ((difference & 0x7800_0000) == 0)
            {
                high = ((high << 4) | 15) & Mask31;
                low = (low << 4) & Mask31;
                target = ((target << 4) | PullBits(4)) & Mask31;
                difference = low ^ high;
            }
            if ((difference & 0x4000_0000) == 0)
            {
                do
                {
                    high = ((high << 1) | 1) & Mask31;
                    low = (low << 1) & Mask31;
                    target = ((target << 1) | PullBits(1)) & Mask31;
                    difference = low ^ high;
                } while ((difference & 0x4000_0000) == 0);
            }
        }
        while ((low & 0x2000_0000) != 0 && (high & 0x2000_0000) == 0)
        {
            low = ((low & 0x1fff_ffff) << 1) & Mask31;
            high = ((high << 1) | 0x4000_0001) & Mask31;
            target = (((target ^ 0x2000_0000) << 1) | PullBits(1)) & Mask31;
        }
        _high = high;
        _low = low;
        _target = target;
    }
}
