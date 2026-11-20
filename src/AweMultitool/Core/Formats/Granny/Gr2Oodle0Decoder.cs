using System.Buffers.Binary;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Expands the original, 2002-era Oodle0 streams embedded in Granny 2 files.</summary>
/// <remarks>
///     This is a managed port of the clean-room MIT implementations in
///     <c>Rasetsuu/blendergranny</c> and <c>Stitchuuuu/granny-ro-js</c>. It is not modern Oodle and does
///     not use or redistribute RAD code. The source implementations were retrieved at commits
///     <c>aec91bbd8e244d82277d1f5435dc20feff3086f9</c> and
///     <c>955189e060bf38270cbc3ea8cba610e98c7f62dc</c>, respectively.
///     MIT License
///     Copyright (c) 2026 ciupix and contributors
///     Copyright (c) 2026 Stitchuuuu &lt;stitchuuuu@icloud.com&gt;
///     Permission is hereby granted, free of charge, to any person obtaining a copy of this software
///     and associated documentation files (the "Software"), to deal in the Software without
///     restriction, including without limitation the rights to use, copy, modify, merge, publish,
///     distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the
///     Software is furnished to do so, subject to the following conditions:
///     The above copyright notice and this permission notice shall be included in all copies or
///     substantial portions of the Software.
///     THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING
///     BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
///     NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
///     DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
///     OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
/// </remarks>
public static class Gr2Oodle0Decoder
{
    private const int HeaderSize = 36;
    private const int BlockCount = 3;
    private const int OffsetSplitShift = 2;
    private const int LowOffsetMask = (1 << OffsetSplitShift) - 1;
    private const int MaximumLengthSymbol = 64;
    private const uint Mask31 = 0x7fff_ffff;
    private const uint OffsetByteMask = 0x1ff;
    private const int MaximumExpandedSize = 256 * 1024 * 1024;
    private const int MaximumExpansionRatio = 1024;
    private const int MaximumAlphabetSize = 1 << 21;

    private static ReadOnlySpan<int> LongLengths => [128, 192, 256, 512];

    /// <summary>Bounds temporary arithmetic models independently of the three in-payload block headers.</summary>
    internal static long EstimateWorkingBytes(uint expandedSize, uint first16Bit, uint first8Bit)
    {
        if (expandedSize == 0) return 0;
        // Each active segment owns 65 length models, a byte model and the low/high offset models.
        // Two ushort arrays grow to the declared alphabet at construction. Include array/object
        // overhead, the sixteen totals and the enclosing segment's reference table.
        static long ModelBytes(int alphabet) => 512 + 2L * sizeof(ushort) * ((alphabet + 5) & ~3);
        var segmentBytes = 2048 + (MaximumLengthSymbol + 1) * ModelBytes(byte.MaxValue) +
            ModelBytes((int)OffsetByteMask) + ModelBytes(LowOffsetMask + 1) + ModelBytes(MaximumAlphabetSize);
        var segments = (first16Bit > 0 ? 1 : 0) + (first8Bit > first16Bit ? 1 : 0) +
            (expandedSize > first8Bit ? 1 : 0);
        return 4096 + segments * segmentBytes;
    }

    /// <summary>Expands one section whose compression value is <see cref="Gr2Compression.Oodle0" />.</summary>
    public static byte[] Decode(Gr2Section section)
    {
        ArgumentNullException.ThrowIfNull(section);
        if (section.Compression != Gr2Compression.Oodle0)
        {
            throw new ArgumentException(
                $"Section {section.Index} uses {section.Compression}, not Oodle0.", nameof(section));
        }

        var expandedSize = section.ExpandedDataSize;
        if (expandedSize == 0)
        {
            return [];
        }

        var compressed = section.Data;
        if (compressed.Length < HeaderSize)
        {
            throw Invalid(section, "stored data is too short for the three 12-byte block headers");
        }

        if (expandedSize < 0 || expandedSize > MaximumExpandedSize ||
            expandedSize > (long)compressed.Length * MaximumExpansionRatio)
        {
            throw Invalid(section, $"expanded size {expandedSize} exceeds the decoder safety cap");
        }

        var headers = ReadHeaders(section, compressed.Span);
        var stops = BlockStops(section);
        var bits = new ArithmeticBits(compressed, HeaderSize);
        var output = new byte[expandedSize];
        var cursor = 0;

        for (var blockIndex = 0; blockIndex < BlockCount; blockIndex++)
        {
            var stop = stops[blockIndex + 1];
            if (stop <= cursor)
            {
                continue;
            }

            var state = new LzState(section, headers[blockIndex]);
            DecodeBlock(section, state, bits, output, ref cursor, stop);
        }

        if (cursor != expandedSize)
        {
            throw Invalid(section, $"expanded {cursor} bytes, expected {expandedSize}");
        }

        return output;
    }

    private static LzHeader[] ReadHeaders(Gr2Section section, ReadOnlySpan<byte> compressed)
    {
        var headers = new LzHeader[BlockCount];
        for (var index = 0; index < BlockCount; index++)
        {
            var offset = index * 12;
            headers[index] = new LzHeader(
                BinaryPrimitives.ReadUInt32LittleEndian(compressed[offset..]),
                BinaryPrimitives.ReadUInt32LittleEndian(compressed[(offset + 4)..]),
                BinaryPrimitives.ReadUInt32LittleEndian(compressed[(offset + 8)..]));
            ValidateHeader(section, index, headers[index]);
        }

        return headers;
    }

    private static void ValidateHeader(Gr2Section section, int blockIndex, LzHeader header)
    {
        if (header.UniqueByteValues > MaximumAlphabetSize ||
            header.UniqueOffsets > MaximumAlphabetSize)
        {
            throw Invalid(
                section,
                $"block {blockIndex} declares an arithmetic alphabet larger than " +
                $"{MaximumAlphabetSize}");
        }
    }

    private static int[] BlockStops(Gr2Section section)
    {
        var first16 = Math.Clamp(section.First16Bit, 0, section.ExpandedDataSize);
        var first8 = Math.Clamp(section.First8Bit, first16, section.ExpandedDataSize);
        return [0, first16, first8, section.ExpandedDataSize];
    }

    private static void DecodeBlock(
        Gr2Section section,
        LzState state,
        ArithmeticBits bits,
        byte[] output,
        ref int cursor,
        int stop)
    {
        while (cursor < stop)
        {
            var lengthSymbol = ReadModelSymbol(
                section,
                state.Lengths[state.LastLength],
                bits,
                MaximumLengthSymbol + 1);
            state.LastLength = lengthSymbol;

            if (lengthSymbol == 0)
            {
                var literal = ReadModelSymbol(section, state.Bytes, bits, state.MaximumByteValue);
                if ((uint)literal > byte.MaxValue)
                {
                    throw Invalid(section, $"decoded invalid literal {literal}");
                }

                output[cursor++] = (byte)literal;
                state.BytesExpanded++;
                continue;
            }

            if ((uint)lengthSymbol > MaximumLengthSymbol)
            {
                throw Invalid(section, $"decoded invalid length symbol {lengthSymbol}");
            }

            var length = lengthSymbol >= MaximumLengthSymbol - 3
                ? LongLengths[lengthSymbol - (MaximumLengthSymbol - 3)]
                : lengthSymbol + 1;
            if (length > stop - cursor)
            {
                throw Invalid(section, $"copy of {length} bytes crosses block stop {stop}");
            }

            var low = ReadModelSymbol(section, state.OffsetLow, bits, state.MaximumOffsetLow);
            var highScale = (Math.Min(state.MaximumOffset, state.BytesExpanded) >> OffsetSplitShift) + 1;
            var high = ReadModelSymbol(section, state.OffsetHigh, bits, highScale);
            var distance = low + 1 + (high << OffsetSplitShift);
            if (distance <= 0 || distance > cursor)
            {
                throw Invalid(section, $"decoded invalid copy distance {distance}");
            }

            for (var count = 0; count < length; count++)
            {
                output[cursor] = output[cursor - distance];
                cursor++;
            }

            state.BytesExpanded += length;
        }
    }

    private static int ReadModelSymbol(
        Gr2Section section,
        ArithmeticModel model,
        ArithmeticBits bits,
        int escapeScale)
    {
        var symbol = model.DecodeSymbol(section, bits);
        if (!symbol.IsEscape)
        {
            return symbol.Value;
        }

        if (escapeScale <= 0)
        {
            throw Invalid(section, "encountered an escape with an empty alphabet");
        }

        var escaped = bits.GetValue(escapeScale);
        model.SetEscaped(symbol.Value, escaped);
        return escaped;
    }

    private static InvalidDataException Invalid(Gr2Section section, string reason)
    {
        return new InvalidDataException($"Granny 2 section {section.Index}: invalid Oodle0 stream: {reason}.");
    }

    private readonly record struct LzHeader(
        uint MaximumOffsetAndByte,
        uint UniqueOffsetAndByte,
        uint UniqueLengths)
    {
        public int MaximumByteValue => (int)(MaximumOffsetAndByte & OffsetByteMask);

        public int MaximumOffset => (int)(MaximumOffsetAndByte >> 9);

        public int UniqueByteValues => (int)(UniqueOffsetAndByte & OffsetByteMask);

        public int UniqueOffsets => (int)(UniqueOffsetAndByte >> 9);

        public int UniqueLengthValues(int lengthSymbol)
        {
            var group = Math.Min(lengthSymbol / (MaximumLengthSymbol / 4), 3);
            return (int)((UniqueLengths >> ((3 - group) * 8)) & byte.MaxValue);
        }
    }

    private sealed class LzState
    {
        public LzState(Gr2Section section, LzHeader header)
        {
            MaximumByteValue = header.MaximumByteValue;
            MaximumOffset = header.MaximumOffset;
            MaximumOffsetLow = Math.Min(MaximumOffset, LowOffsetMask + 1);
            Bytes = new ArithmeticModel(section, header.UniqueByteValues);
            Lengths = new ArithmeticModel[MaximumLengthSymbol + 1];
            for (var index = 0; index < Lengths.Length; index++)
            {
                Lengths[index] = new ArithmeticModel(section, header.UniqueLengthValues(index));
            }

            OffsetLow = new ArithmeticModel(section, MaximumOffsetLow);
            OffsetHigh = new ArithmeticModel(section, header.UniqueOffsets);
        }

        public int MaximumByteValue { get; }

        public int MaximumOffset { get; }

        public int MaximumOffsetLow { get; }

        public ArithmeticModel Bytes { get; }

        public ArithmeticModel[] Lengths { get; }

        public ArithmeticModel OffsetLow { get; }

        public ArithmeticModel OffsetHigh { get; }

        public int BytesExpanded { get; set; }

        public int LastLength { get; set; }
    }

    private sealed class VariableBits(ReadOnlyMemory<byte> data, int offset)
    {
        private readonly ReadOnlyMemory<byte> data = data;
        private int bitLength;
        private uint bits;
        private int cursor = offset;

        public uint Get(int count)
        {
            if (count == 0)
            {
                return 0;
            }

            var mask = (1u << count) - 1;
            if (bitLength >= count)
            {
                var value = bits & mask;
                bits >>= count;
                bitLength -= count;
                return value;
            }

            var word = ReadPaddedUInt32(data.Span, cursor);
            cursor += 4;
            var needed = count - bitLength;
            var lowMask = (1u << needed) - 1;
            var result = (bits | ((word & lowMask) << bitLength)) & mask;
            bits = word >> needed;
            bitLength += 32 - count;
            return result;
        }

        public uint GetOne()
        {
            if (bitLength != 0)
            {
                var value = bits & 1;
                bits >>= 1;
                bitLength--;
                return value;
            }

            var word = ReadPaddedUInt32(data.Span, cursor);
            cursor += 4;
            bits = word >> 1;
            bitLength = 31;
            return word & 1;
        }

        private static uint ReadPaddedUInt32(ReadOnlySpan<byte> bytes, int offset)
        {
            if ((uint)offset >= (uint)bytes.Length)
            {
                return 0;
            }

            if (offset <= bytes.Length - sizeof(uint))
            {
                return BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);
            }

            uint value = 0;
            for (var index = 0; index < sizeof(uint) && offset + index < bytes.Length; index++)
            {
                value |= (uint)bytes[offset + index] << (index * 8);
            }

            return value;
        }
    }

    private sealed class ArithmeticBits
    {
        private readonly VariableBits variableBits;
        private uint code;
        private uint high = Mask31;
        private uint low;

        public ArithmeticBits(ReadOnlyMemory<byte> data, int offset)
        {
            variableBits = new VariableBits(data, offset);
            code = ReverseBits(variableBits.Get(31), 31);
        }

        public int GetCount(int scale)
        {
            if (scale <= 0)
            {
                return 0;
            }

            var numerator = ((ulong)(code - low) + 1) * (uint)scale - 1;
            var denominator = (ulong)(high - low) + 1;
            return (int)(numerator / denominator);
        }

        public int GetValue(int scale)
        {
            var value = Math.Min(GetCount(scale), scale - 1);
            Remove(value, 1, scale);
            return value;
        }

        public void Remove(int start, int count, int scale)
        {
            if (scale <= 0)
            {
                return;
            }

            var width = (ulong)(high - low) + 1;
            high = unchecked((uint)(low + width * (uint)(start + count) / (uint)scale - 1));
            low = unchecked((uint)(low + width * (uint)start / (uint)scale));

            if (((high ^ low) & 0x4000_0000) == 0)
            {
                while (((high ^ low) & 0x7f80_0000) == 0)
                {
                    low <<= 8;
                    high = (high << 8) | 0xff;
                    var next = variableBits.Get(8);
                    code = (code << 8) |
                           (ReverseBits(next & 0xf, 4) << 4) |
                           ReverseBits(next >> 4, 4);
                }

                if (((high ^ low) & 0x7800_0000) == 0)
                {
                    low <<= 4;
                    high = (high << 4) | 0xf;
                    code = (code << 4) | ReverseBits(variableBits.Get(4), 4);
                }

                while (((high ^ low) & 0x4000_0000) == 0)
                {
                    low <<= 1;
                    high = (high << 1) | 1;
                    code = (code << 1) | variableBits.GetOne();
                }
            }

            while ((low & 0x2000_0000) != 0 && (high & 0x2000_0000) == 0)
            {
                code ^= 0x2000_0000;
                low = (low & 0x1fff_ffff) << 1;
                high = (high << 1) | 0x4000_0001;
                code = (code << 1) | variableBits.GetOne();
            }

            high &= Mask31;
            low &= Mask31;
            code &= Mask31;
        }

        private static uint ReverseBits(uint value, int count)
        {
            uint result = 0;
            for (var index = 0; index < count; index++)
            {
                result = (result << 1) | ((value >> index) & 1);
            }

            return result;
        }
    }

    private sealed class ArithmeticModel
    {
        private const int RescaleThreshold = 16_384;
        private readonly ushort[] counts;
        private readonly ushort[] totals = new ushort[16];
        private readonly int uniqueValues;
        private readonly ushort[] values;
        private int binShift;
        private int lastBinStart;
        private int number;

        public ArithmeticModel(Gr2Section section, int uniqueValues)
        {
            if ((uint)uniqueValues > MaximumAlphabetSize)
            {
                throw Invalid(section, $"arithmetic alphabet {uniqueValues} exceeds the safety cap");
            }

            this.uniqueValues = uniqueValues;
            var arrayLength = (uniqueValues + 5) & ~3;
            counts = new ushort[arrayLength];
            values = new ushort[arrayLength];
            (_, binShift, lastBinStart) = BestShift(uniqueValues + 1);
            QuickIncrement(0, 3);
        }

        public DecodedSymbol DecodeSymbol(Gr2Section section, ArithmeticBits bits)
        {
            if (totals[15] >= RescaleThreshold)
            {
                Rescale();
            }

            var scale = totals[15];
            var count = bits.GetCount(scale);
            var (position, start) = FindPosition(section, count);
            var oldCount = counts[position];
            IncrementTotals(position, 1);
            bits.Remove(start, oldCount, totals[15] - 1);
            counts[position] = unchecked((ushort)(counts[position] + 1));

            if (position != 0)
            {
                return new DecodedSymbol(false, values[position]);
            }

            number++;
            if (number >= counts.Length)
            {
                throw Invalid(section, "escape exceeded its arithmetic model capacity");
            }

            QuickIncrement(number, 2);
            if (number == uniqueValues)
            {
                Decrement(0, counts[0]);
            }

            return new DecodedSymbol(true, number);
        }

        public void SetEscaped(int position, int value)
        {
            values[position] = unchecked((ushort)value);
        }

        private (int Position, int Start) FindPosition(Gr2Section section, int count)
        {
            var lowBin = 0;
            var highBin = totals.Length;
            while (lowBin < highBin)
            {
                var middle = (lowBin + highBin) >> 1;
                if (count < totals[middle])
                {
                    highBin = middle;
                }
                else
                {
                    lowBin = middle + 1;
                }
            }

            var bin = lowBin;
            var position = bin < 15 ? bin << binShift : lastBinStart;
            var end = bin < 15 ? Math.Min(position + (1 << binShift), counts.Length) : counts.Length;
            var start = bin > 0 ? totals[bin - 1] : 0;
            while (position < end)
            {
                var entry = counts[position];
                if (count < start + entry)
                {
                    return (position, start);
                }

                start += entry;
                position++;
            }

            throw Invalid(section, $"arithmetic count {count} lies outside total {start}");
        }

        private void QuickIncrement(int value, int amount)
        {
            IncrementTotals(value, amount);
            counts[value] = unchecked((ushort)(counts[value] + amount));
        }

        private void IncrementTotals(int value, int amount)
        {
            if (value >= lastBinStart)
            {
                totals[15] = unchecked((ushort)(totals[15] + amount));
                return;
            }

            for (var index = value >> binShift; index < totals.Length; index++)
            {
                totals[index] = unchecked((ushort)(totals[index] + amount));
            }
        }

        private void Decrement(int value, int amount)
        {
            counts[value] = unchecked((ushort)(counts[value] - amount));
            if (value >= lastBinStart)
            {
                totals[15] = unchecked((ushort)(totals[15] - amount));
                return;
            }

            for (var index = value >> binShift; index < totals.Length; index++)
            {
                totals[index] = unchecked((ushort)(totals[index] - amount));
            }
        }

        private void Rescale()
        {
            (_, binShift, lastBinStart) = BestShift(number + 1);
            Span<int> bins = stackalloc int[16];
            counts[0] >>= 1;
            bins[0 < lastBinStart ? 0 : 15] += counts[0];

            var maximumCount = 0;
            var maximumPosition = 0;
            var position = 1;
            var done = false;
            while (position <= number && !done)
            {
                while (counts[position] <= 1)
                {
                    if (position < number)
                    {
                        counts[position] = counts[number];
                        values[position] = values[number];
                        counts[number] = 0;
                        number--;
                    }
                    else
                    {
                        counts[position] = 0;
                        number--;
                        done = true;
                        break;
                    }
                }

                if (done)
                {
                    break;
                }

                counts[position] >>= 1;
                if (counts[position] > maximumCount)
                {
                    maximumCount = counts[position];
                    maximumPosition = position;
                }

                bins[position < lastBinStart ? position >> binShift : 15] += counts[position];
                position++;
            }

            if (maximumCount != 0)
            {
                var swapPosition = number < lastBinStart
                    ? (number >> binShift) << binShift
                    : lastBinStart;
                if (swapPosition == 0)
                {
                    swapPosition = 1;
                }

                if (maximumPosition != swapPosition)
                {
                    var oldCount = counts[swapPosition];
                    counts[swapPosition] = counts[maximumPosition];
                    bins[swapPosition < lastBinStart ? swapPosition >> binShift : 15] +=
                        -oldCount + counts[swapPosition];
                    bins[maximumPosition < lastBinStart ? maximumPosition >> binShift : 15] +=
                        oldCount - counts[swapPosition];
                    counts[maximumPosition] = oldCount;
                    (values[swapPosition], values[maximumPosition]) =
                        (values[maximumPosition], values[swapPosition]);
                }
            }

            if (number != uniqueValues && counts[0] == 0)
            {
                counts[0] += 2;
                bins[0 < lastBinStart ? 0 : 15] += 2;
            }

            var running = 0;
            for (var index = 0; index < bins.Length; index++)
            {
                running += bins[index];
                totals[index] = unchecked((ushort)running);
            }
        }

        private static (int BinSize, int BinShift, int LastBinStart) BestShift(int value)
        {
            if (value < 6)
            {
                return (0, 15, 0);
            }

            var bestMaximum = uint.MaxValue;
            var bestBin = 0;
            for (var index = 0; index < 16; index++)
            {
                var size = 1 << index;
                var binCount = Math.Min((value + size - 1) / size, 16);
                var last = value - size * (binCount - 1);
                if (last < size)
                {
                    last = size;
                }

                if (last < bestMaximum)
                {
                    bestBin = index;
                    bestMaximum = (uint)last;
                }

                if (size > value)
                {
                    break;
                }
            }

            var binSize = 1 << bestBin;
            return (binSize, bestBin, 15 * binSize);
        }
    }

    private readonly record struct DecodedSymbol(bool IsEscape, int Value);
}
