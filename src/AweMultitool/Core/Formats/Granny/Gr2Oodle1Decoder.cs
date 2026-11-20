using System.Buffers.Binary;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Decodes Granny's legacy Oodle1 section format.</summary>
/// <remarks>
///     This is the old Granny-specific LZ/arithmetic codec, not the modern RAD Oodle library. The
///     implementation is a C# adaptation of CarbonEngineJS's Boost-licensed port of the nwn2mdk
///     decoder. CarbonEngineJS was retrieved at commit
///     <c>c88e9c63016b30cb021e7f204ba7af6f6f58b2d7</c>. See THIRD-PARTY-NOTICES.md.
/// </remarks>
public static class Gr2Oodle1Decoder
{
    private const int ParameterBytes = 36;
    private const int StreamPadding = 8;
    private const int OutputSlack = 512;
    private const int MaximumExpandedSize = 256 * 1024 * 1024;
    private const int MaximumExpansionRatio = 1024;

    private static readonly int[] LongBackReferenceSizes = [128, 192, 256, 512];

    /// <summary>Bounds temporary decoder storage independently of the compressed stream's parameter words.</summary>
    internal static long EstimateWorkingBytes(uint storedSize, uint expandedSize)
    {
        if (expandedSize == 0) return 0;
        // Each segment has 71 fixed windows. A middle window is reachable only for each 1024
        // bytes in that segment's decoded history, with at most 8192 from the 23-bit header.
        var midWindows = Math.Min(3L * 8192, 3L + expandedSize / 1024);
        var fixedBytes = 4096 + 1024L * (3 * 71 + midWindows);
        // A literal costs two symbol reads per output byte. A copy costs four and emits at least
        // two bytes. Each read can add one ushort to each of three geometrically grown lists.
        // 64 bytes per symbol covers their capacity growth and retired backing arrays; each
        // window's initial lists, arrays and allocation headers have a separate fixed allowance.
        // Include the padded output and input copy. The returned unpadded section is accounted separately.
        return fixedBytes + storedSize + StreamPadding + expandedSize + OutputSlack +
            128L * (expandedSize + (long)OutputSlack);
    }

    /// <summary>Expands one section whose compression value is <see cref="Gr2Compression.Oodle1" />.</summary>
    public static byte[] Decode(Gr2Section section)
    {
        ArgumentNullException.ThrowIfNull(section);
        if (section.Compression != Gr2Compression.Oodle1)
        {
            throw new ArgumentException(
                $"Section {section.Index} uses {section.Compression}, not Oodle1.", nameof(section));
        }

        return Decompress(
            section.Data.Span,
            section.ExpandedDataSize,
            section.First16Bit,
            section.First8Bit);
    }

    internal static byte[] Decompress(
        ReadOnlySpan<byte> compressed, int expandedSize, int first16Bit, int first8Bit)
    {
        if (expandedSize < 0 || first16Bit < 0 || first16Bit > first8Bit ||
            first8Bit > expandedSize)
        {
            throw new InvalidDataException("Oodle1 output stops are invalid.");
        }

        if (expandedSize == 0)
        {
            return [];
        }

        if (expandedSize > MaximumExpandedSize ||
            expandedSize > (long)compressed.Length * MaximumExpansionRatio)
        {
            throw new InvalidDataException(
                $"Oodle1 expanded size {expandedSize} exceeds the decoder safety cap.");
        }

        if (compressed.Length <= ParameterBytes)
        {
            throw new InvalidDataException("Oodle1 data is too short for its parameters and stream.");
        }

        Span<Parameters> parameters = stackalloc Parameters[3];
        for (var index = 0; index < parameters.Length; index++)
        {
            parameters[index] = Parameters.Read(compressed.Slice(index * 12, 12));
        }

        var stream = new byte[checked(compressed.Length - ParameterBytes + StreamPadding)];
        compressed[ParameterBytes..].CopyTo(stream);
        var decoder = new ArithmeticDecoder(stream);
        var output = new byte[checked(expandedSize + OutputSlack)];
        Span<int> stops = [first16Bit, first8Bit, expandedSize];

        var cursor = 0;
        for (var segment = 0; segment < stops.Length; segment++)
        {
            if (cursor >= stops[segment]) continue;
            var dictionary = new Dictionary(parameters[segment], stops[segment] - cursor);
            while (cursor < stops[segment])
            {
                cursor += dictionary.DecompressBlock(decoder, output, cursor);
            }
        }

        return output[..expandedSize];
    }

    private readonly record struct Parameters(
        int DecodedValueMax,
        int BackReferenceValueMax,
        int DecodedCount,
        int HighBitCount,
        byte SizeCount0,
        byte SizeCount1,
        byte SizeCount2,
        byte SizeCount3)
    {
        public byte SizeCount(int index)
        {
            return index switch
            {
                0 => SizeCount0,
                1 => SizeCount1,
                2 => SizeCount2,
                3 => SizeCount3,
                _ => throw new ArgumentOutOfRangeException(nameof(index))
            };
        }

        public static Parameters Read(ReadOnlySpan<byte> data)
        {
            var first = BinaryPrimitives.ReadUInt32LittleEndian(data);
            var second = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
            return new Parameters(
                (int)(first & 0x1ff),
                (int)(first >> 9),
                (int)(second & 0x1ff),
                (int)((second >> 19) & 0x1fff),
                data[8], data[9], data[10], data[11]);
        }
    }

    private sealed class ArithmeticDecoder(byte[] stream)
    {
        private uint _denominator = 0x80;
        private uint _nextDenominator;
        private uint _numerator = (uint)(stream[0] >> 1);
        private int _position;

        public int ReadCumulative(int maximum)
        {
            if (maximum <= 0)
            {
                throw new InvalidDataException("Oodle1 requested an empty arithmetic range.");
            }

            while (_denominator <= 0x800000)
            {
                if (_position + 1 >= stream.Length)
                {
                    throw new InvalidDataException("Oodle1 arithmetic stream is truncated.");
                }

                _denominator = unchecked(_denominator << 8);
                _numerator = unchecked(
                    (_numerator << 8) |
                    (uint)((stream[_position] << 7) & 0x80) |
                    (uint)((stream[_position + 1] >> 1) & 0x7f));
                _position++;
            }

            _nextDenominator = _denominator / (uint)maximum;
            return (int)Math.Min(_numerator / _nextDenominator, (uint)(maximum - 1));
        }

        public int Commit(int maximum, int value, int width)
        {
            _numerator = unchecked(_numerator - _nextDenominator * (uint)value);
            _denominator = value + width < maximum
                ? _nextDenominator * (uint)width
                : unchecked(_denominator - _nextDenominator * (uint)value);
            return value;
        }

        public int DecodeAndCommit(int maximum)
        {
            return Commit(maximum, ReadCumulative(maximum), 1);
        }
    }

    private sealed class WeightedWindow
    {
        private readonly int _countCap;
        private readonly uint _increaseCap;
        private readonly List<ushort> _ranges = [0, 0x4000];
        private readonly List<ushort> _values = [0];
        private readonly uint _weightRebuild;
        private readonly List<ushort> _weights = [4];
        private uint _increase = 4;
        private uint _rangeRebuild = 8;
        private uint _total = 4;

        public WeightedWindow(int maximumValue, int countCap)
        {
            _countCap = countCap + 1;
            _weightRebuild = (uint)Math.Max(256, Math.Min(32 * maximumValue, 15160));
            _increaseCap = maximumValue > 64
                ? (uint)Math.Min(2 * maximumValue, ((int)_weightRebuild >> 1) - 32)
                : 128;
        }

        public ushort StoreValue(int index, int value)
        {
            var stored = checked((ushort)value);
            _values[index] = stored;
            return stored;
        }

        public DecodedSymbol DecodeSymbol(ArithmeticDecoder decoder)
        {
            if (_total >= _rangeRebuild)
            {
                if (_rangeRebuild >= _weightRebuild)
                {
                    RebuildWeights();
                }

                RebuildRanges();
            }

            var value = decoder.ReadCumulative(0x4000);
            var low = 0;
            var high = _ranges.Count;
            while (low < high)
            {
                var middle = (low + high) >> 1;
                if (_ranges[middle] <= value)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            var rangeIndex = Math.Max(0, low - 1);
            decoder.Commit(
                0x4000,
                _ranges[rangeIndex],
                _ranges[rangeIndex + 1] - _ranges[rangeIndex]);
            _weights[rangeIndex]++;
            _total++;

            if (rangeIndex > 0)
            {
                return new DecodedSymbol(-1, _values[rangeIndex]);
            }

            if (_weights.Count >= _ranges.Count && decoder.DecodeAndCommit(2) == 1)
            {
                var index = _ranges.Count +
                    decoder.DecodeAndCommit(_weights.Count - _ranges.Count + 1) - 1;
                _weights[index] += 2;
                _total += 2;
                return new DecodedSymbol(-1, _values[index]);
            }

            _values.Add(0);
            _weights.Add(2);
            _total += 2;
            if (_weights.Count == _countCap)
            {
                _total -= _weights[0];
                _weights[0] = 0;
            }

            return new DecodedSymbol(_values.Count - 1, 0);
        }

        private void RebuildRanges()
        {
            _ranges.Clear();
            var rangeWeight = 8u * 0x4000u / _total;
            uint rangeStart = 0;
            foreach (var weight in _weights)
            {
                _ranges.Add(checked((ushort)rangeStart));
                rangeStart += weight * rangeWeight / 8;
            }

            _ranges.Add(0x4000);
            if (_increase > _increaseCap >> 1)
            {
                _rangeRebuild = _total + _increaseCap;
            }
            else
            {
                _increase <<= 1;
                _rangeRebuild = _total + _increase;
            }
        }

        private void RebuildWeights()
        {
            uint total = 0;
            for (var index = 0; index < _weights.Count; index++)
            {
                _weights[index] >>= 1;
                total += _weights[index];
            }

            _total = total;
            for (var index = 1; index < _weights.Count; index++)
            {
                while (index < _weights.Count && _weights[index] == 0)
                {
                    var last = _weights.Count - 1;
                    _weights[index] = _weights[last];
                    _values[index] = _values[last];
                    _weights.RemoveAt(last);
                    _values.RemoveAt(last);
                }
            }

            var maximumIndex = -1;
            ushort maximumWeight = 0;
            for (var index = 1; index < _weights.Count; index++)
            {
                if (_weights[index] > maximumWeight)
                {
                    maximumIndex = index;
                    maximumWeight = _weights[index];
                }
            }

            if (maximumIndex >= 0)
            {
                var last = _weights.Count - 1;
                (_weights[maximumIndex], _weights[last]) = (_weights[last], _weights[maximumIndex]);
                (_values[maximumIndex], _values[last]) = (_values[last], _values[maximumIndex]);
            }

            if (_weights.Count < _countCap && _weights[0] == 0)
            {
                _weights[0] = 1;
                _total++;
            }
        }
    }

    private sealed class Dictionary
    {
        private readonly int _backReferenceValueMax;
        private readonly int _decodedValueMax;
        private readonly WeightedWindow[] _decodedWindows;
        private readonly WeightedWindow _highBitWindow;
        private readonly int _lowBitValueMax;
        private readonly WeightedWindow _lowBitWindow;
        private readonly WeightedWindow[] _midBitWindows;
        private readonly WeightedWindow[] _sizeWindows;
        private int _backReferenceSize;
        private int _decodedSize;

        public Dictionary(Parameters parameters, int segmentBytes)
        {
            _decodedValueMax = parameters.DecodedValueMax;
            _backReferenceValueMax = parameters.BackReferenceValueMax;
            _lowBitValueMax = Math.Min(_backReferenceValueMax + 1, 4);
            var midBitValueMax = Math.Min(_backReferenceValueMax / 4 + 1, 256);
            var highBitValueMax = _backReferenceValueMax / 1024 + 1;

            _lowBitWindow = new WeightedWindow(_lowBitValueMax - 1, _lowBitValueMax);
            _highBitWindow = new WeightedWindow(highBitValueMax - 1, parameters.HighBitCount + 1);
            // DecodeValue's high symbol is selected from min(decodedSize, declared maximum).
            // The current segment therefore cannot address any larger middle-window index.
            _midBitWindows = new WeightedWindow[Math.Min(highBitValueMax, (segmentBytes - 1) / 1024 + 1)];
            for (var index = 0; index < _midBitWindows.Length; index++)
            {
                _midBitWindows[index] = new WeightedWindow(midBitValueMax - 1, midBitValueMax);
            }

            _decodedWindows = new WeightedWindow[4];
            for (var index = 0; index < _decodedWindows.Length; index++)
            {
                _decodedWindows[index] =
                    new WeightedWindow(_decodedValueMax - 1, parameters.DecodedCount);
            }

            _sizeWindows = new WeightedWindow[65];
            for (var group = 0; group < 4; group++)
            {
                for (var index = 0; index < 16; index++)
                {
                    _sizeWindows[group * 16 + index] =
                        new WeightedWindow(64, parameters.SizeCount(3 - group));
                }
            }

            _sizeWindows[64] = new WeightedWindow(64, parameters.SizeCount(0));
        }

        public int DecompressBlock(ArithmeticDecoder decoder, byte[] output, int cursor)
        {
            var sizeWindow = _sizeWindows[_backReferenceSize];
            var sizeSymbol = sizeWindow.DecodeSymbol(decoder);
            if (sizeSymbol.NewIndex >= 0)
            {
                sizeSymbol = sizeSymbol with
                {
                    Value = sizeWindow.StoreValue(
                        sizeSymbol.NewIndex, decoder.DecodeAndCommit(_sizeWindows.Length))
                };
            }

            _backReferenceSize = sizeSymbol.Value;
            if (_backReferenceSize == 0)
            {
                var literalWindow = _decodedWindows[cursor & 3];
                var literal = literalWindow.DecodeSymbol(decoder);
                if (literal.NewIndex >= 0)
                {
                    literal = literal with
                    {
                        Value = literalWindow.StoreValue(
                            literal.NewIndex, decoder.DecodeAndCommit(_decodedValueMax))
                    };
                }

                if ((uint)cursor >= (uint)output.Length)
                {
                    throw new InvalidDataException("Oodle1 literal exceeds its output buffer.");
                }

                output[cursor] = (byte)literal.Value;
                _decodedSize++;
                return 1;
            }

            var copyLength = _backReferenceSize < 61
                ? _backReferenceSize + 1
                : LongBackReferenceSizes[_backReferenceSize - 61];
            var backReferenceRange = Math.Min(_backReferenceValueMax, _decodedSize);

            var low = DecodeValue(_lowBitWindow, decoder, _lowBitValueMax);
            var high = DecodeValue(
                _highBitWindow, decoder, backReferenceRange / 1024 + 1);
            if ((uint)high >= (uint)_midBitWindows.Length)
            {
                throw new InvalidDataException("Oodle1 high back-reference symbol is invalid.");
            }

            var middleWindow = _midBitWindows[high];
            var middle = DecodeValue(
                middleWindow, decoder, Math.Min(backReferenceRange / 4 + 1, 256));
            var offset = (high << 10) + (middle << 2) + low + 1;
            if (offset > cursor || cursor > output.Length - copyLength)
            {
                throw new InvalidDataException("Oodle1 back-reference is outside its output buffer.");
            }

            _decodedSize += copyLength;
            for (var index = 0; index < copyLength; index++)
            {
                output[cursor + index] = output[cursor - offset + index];
            }

            return copyLength;
        }

        private static int DecodeValue(
            WeightedWindow window, ArithmeticDecoder decoder, int maximum)
        {
            var symbol = window.DecodeSymbol(decoder);
            return symbol.NewIndex >= 0
                ? window.StoreValue(symbol.NewIndex, decoder.DecodeAndCommit(maximum))
                : symbol.Value;
        }
    }

    private readonly record struct DecodedSymbol(int NewIndex, ushort Value);
}
