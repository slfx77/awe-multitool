// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Granny.Textures;

/// <summary>Decodes the bounded Bink1 alphabet using live frequencies and a periodically rebuilt fourteen-bit table.</summary>
/// <remarks>Escape tokens are complemented slot indices. A caller must supply the escaped literal before
/// decoding another symbol. Instances are sequential and are discarded after cancellation or malformed input.</remarks>
internal sealed class Gr2Bink1ArithmeticModel : IGr2BinkArithmeticModel
{
    private const int MaximumAlphabet = 8192;
    private const int CodingScale = 0x4000;
    private readonly int[] _frequencies;
    private readonly int[] _cumulative;
    private readonly ushort[] _values;
    private readonly int _capacity;
    private readonly int _maximumValue;
    private readonly int _rescaleLimit;
    private readonly int _intervalCap;
    private IGr2BinkRangeDecoder? _decoder;
    private int _total = 4;
    private int _nextRebuild = 8;
    private int _interval = 4;
    private int _liveCount;
    private int _builtCount;
    private int _pendingEscapeSlot;

    /// <summary>Allocates bounded symbol tables and initializes the frozen table to the escape interval.</summary>
    /// <param name="maximumValue">The unsigned sixteen-bit maximum used to schedule model rebuilding.</param>
    /// <param name="uniqueValues">The positive maximum learned-symbol count, limited to 8192.</param>
    /// <exception cref="ArgumentOutOfRangeException">The maximum or learned-symbol count is outside supported bounds.</exception>
    internal Gr2Bink1ArithmeticModel(int maximumValue, int uniqueValues)
    {
        if (maximumValue is < 0 or > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(maximumValue));
        if (uniqueValues is < 1 or > MaximumAlphabet)
            throw new ArgumentOutOfRangeException(nameof(uniqueValues));
        _capacity = uniqueValues;
        _maximumValue = maximumValue;
        _frequencies = new int[uniqueValues + 1];
        _cumulative = new int[uniqueValues + 2];
        _values = new ushort[uniqueValues + 1];
        _frequencies[0] = 4;
        _cumulative[1] = CodingScale;
        _rescaleLimit = Math.Clamp(maximumValue * 32, 256, 15160);
        var twiceMaximum = maximumValue * 2;
        _intervalCap = twiceMaximum < 128
            ? 128
            : Math.Min(twiceMaximum, (_rescaleLimit >> 1) - 32);
    }

    /// <summary>Decodes a known literal or returns a negative slot token requiring the caller's new literal.</summary>
    /// <param name="decoder">The owning sequential arithmetic source, also used for cancellation checks.</param>
    /// <returns>A known unsigned literal or a complemented slot index for <see cref="SetDecompressed"/>.</returns>
    /// <exception cref="ArgumentNullException">The decoder is null.</exception>
    /// <exception cref="InvalidOperationException">The preceding escaped literal is still pending.</exception>
    /// <exception cref="InvalidDataException">A frequency, interval or learned-symbol count is malformed.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    public int Decompress(IGr2BinkRangeDecoder decoder)
    {
        ArgumentNullException.ThrowIfNull(decoder);
        _decoder = decoder;
        CheckCancellation();
        if (_pendingEscapeSlot != 0)
            throw new InvalidOperationException("The preceding Granny Bink1 escape requires its decoded literal.");
        if (_total >= _nextRebuild)
        {
            if (_nextRebuild >= _rescaleLimit)
                Rescale();
            Rebuild();
        }

        var slot = FindSlot(decoder.Get(CodingScale));
        decoder.Remove(_cumulative[slot], _cumulative[slot + 1] - _cumulative[slot], CodingScale);
        _frequencies[slot]++;
        _total++;
        if (slot != 0)
            return _values[slot];

        if (_liveCount > _builtCount && decoder.GetValue(2) != 0)
        {
            var pendingIndex = decoder.GetValue(_liveCount - _builtCount);
            if ((uint)pendingIndex >= (uint)(_liveCount - _builtCount))
                throw new InvalidDataException("The Granny Bink1 pending-symbol index exceeds its alphabet.");
            slot = _builtCount + 1 + pendingIndex;
            _frequencies[slot] += 2;
            _total += 2;
            return _values[slot];
        }

        if (_liveCount >= _capacity)
            throw new InvalidDataException("The Granny Bink1 escape exceeds the admitted alphabet.");
        _liveCount++;
        _frequencies[_liveCount] += 2;
        _total += 2;
        if (_liveCount == _capacity)
        {
            _total -= _frequencies[0];
            _frequencies[0] = 0;
        }
        _pendingEscapeSlot = _liveCount;
        return ~_pendingEscapeSlot;
    }

    /// <summary>Stores the literal associated with the currently pending escape without changing its frequency.</summary>
    /// <param name="escaped">The negative slot token returned by this model.</param>
    /// <param name="value">The decoded unsigned literal, bounded by the model's declared maximum.</param>
    /// <exception cref="ArgumentException">The token does not identify the pending escape.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The literal exceeds the model's declared maximum.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    public void SetDecompressed(int escaped, int value)
    {
        CheckCancellation();
        if (escaped >= 0 || _pendingEscapeSlot == 0 || ~escaped != _pendingEscapeSlot)
            throw new ArgumentException("The token must identify the pending Granny Bink1 escape.", nameof(escaped));
        if (value < 0 || value > _maximumValue)
            throw new ArgumentOutOfRangeException(nameof(value));
        _values[_pendingEscapeSlot] = (ushort)value;
        _pendingEscapeSlot = 0;
    }

    /// <summary>Checks the token belonging to the latest source without creating another cancellation owner.</summary>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    private void CheckCancellation() => _decoder?.ThrowIfCancellationRequested();

    /// <summary>Finds the nonempty frozen interval containing an admitted fourteen-bit cumulative offset.</summary>
    /// <param name="offset">The cumulative offset from the range decoder.</param>
    /// <returns>A slot between zero and the last rebuilt symbol.</returns>
    /// <exception cref="InvalidDataException">The offset does not select a nonempty admitted interval.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    private int FindSlot(int offset)
    {
        if ((uint)offset >= CodingScale)
            throw new InvalidDataException("The Granny Bink1 cumulative offset exceeds its coding scale.");
        var first = 0;
        var last = _builtCount + 1;
        while (first < last)
        {
            CheckCancellation();
            var middle = first + ((last - first) >> 1);
            if (_cumulative[middle + 1] <= offset)
                first = middle + 1;
            else
                last = middle;
        }
        if (first > _builtCount || _cumulative[first] > offset || _cumulative[first + 1] <= offset)
            throw new InvalidDataException("The Granny Bink1 offset does not identify an admitted symbol.");
        return first;
    }

    /// <summary>Freezes live frequencies into a fourteen-bit table and schedules the next bounded rebuild.</summary>
    /// <exception cref="InvalidDataException">The frequency total is empty or produces an invalid cumulative table.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    private void Rebuild()
    {
        CheckCancellation();
        if (_total <= 0 || _total >= CodingScale)
            throw new InvalidDataException("The Granny Bink1 live frequency total is outside its supported range.");
        var factor = 0x20000 / _total;
        var cumulative = 0;
        _cumulative[0] = 0;
        for (var index = 0; index <= _liveCount; index++)
        {
            CheckCancellation();
            cumulative += (_frequencies[index] * factor) >> 3;
            if (cumulative > CodingScale)
                throw new InvalidDataException("The Granny Bink1 cumulative table exceeds its coding scale.");
            _cumulative[index + 1] = cumulative;
        }
        _cumulative[_liveCount + 1] = CodingScale;
        _builtCount = _liveCount;
        var doubledInterval = _interval * 2;
        if (doubledInterval <= _intervalCap)
        {
            _interval = doubledInterval;
            _nextRebuild = _total + _interval;
        }
        else
        {
            _nextRebuild = _total + _intervalCap;
        }
    }

    /// <summary>Halves retained frequencies, removes rare symbols and moves the most frequent symbol to the final slot.</summary>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    private void Rescale()
    {
        CheckCancellation();
        _frequencies[0] >>= 1;
        _total = _frequencies[0];
        var largestFrequency = 0;
        var largestSlot = 0;
        for (var slot = 1; slot <= _liveCount; slot++)
        {
            CheckCancellation();
            while (_frequencies[slot] <= 1)
            {
                CheckCancellation();
                if (slot >= _liveCount)
                {
                    _frequencies[slot] = 0;
                    _liveCount--;
                    break;
                }
                _frequencies[slot] = _frequencies[_liveCount];
                _frequencies[_liveCount] = 0;
                _values[slot] = _values[_liveCount];
                _liveCount--;
            }
            if (slot > _liveCount)
                break;
            _frequencies[slot] >>= 1;
            _total += _frequencies[slot];
            if (_frequencies[slot] > largestFrequency)
            {
                largestFrequency = _frequencies[slot];
                largestSlot = slot;
            }
        }
        if (largestFrequency > 0 && _liveCount > 0 && largestSlot != _liveCount)
        {
            (_frequencies[largestSlot], _frequencies[_liveCount]) =
                (_frequencies[_liveCount], _frequencies[largestSlot]);
            (_values[largestSlot], _values[_liveCount]) = (_values[_liveCount], _values[largestSlot]);
        }
        if (_liveCount < _capacity && _frequencies[0] == 0)
        {
            _frequencies[0] = 1;
            _total++;
        }
    }
}
