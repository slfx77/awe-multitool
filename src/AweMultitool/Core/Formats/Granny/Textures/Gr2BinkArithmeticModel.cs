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

namespace AweMultitool.Core.Formats.Granny.Textures;

/// <summary>Decodes a bounded adaptive Granny Bink alphabet with sixteen cumulative-frequency bands.</summary>
/// <remarks>Escapes are negative slot tokens; callers must supply each escaped literal before decoding
/// another symbol. Instances are sequential and must be discarded after cancellation or malformed input.</remarks>
internal sealed class Gr2BinkArithmeticModel : IGr2BinkArithmeticModel
{
    private const int MaximumAlphabet = 8192;
    private const int RescaleTrigger = 0x4000;
    private readonly ushort[] _cumulativeCounts = new ushort[16];
    private readonly ushort[] _singleCounts;
    private readonly ushort[] _values;
    private readonly int _uniqueCount;
    private readonly CancellationToken _cancellationToken;
    private IGr2BinkRangeDecoder? _sourceDecoder;
    private int _singlesLength;
    private int _bandBoundary;
    private int _shiftDepth;
    private int _bucketSize;
    private int _pendingEscapeSlot;

    /// <summary>Allocates the admitted alphabet and initializes the escape frequency to three.</summary>
    /// <param name="maximumValue">The format's unsigned sixteen-bit literal maximum; decoding stores literals supplied by the caller.</param>
    /// <param name="uniqueValues">The positive maximum number of learned symbols, limited to 8192.</param>
    /// <param name="cancellationToken">Optional cancellation for model initialization and subsequent operations.</param>
    /// <exception cref="ArgumentOutOfRangeException">The literal maximum or alphabet size exceeds its supported bounds.</exception>
    /// <exception cref="OperationCanceledException">Initialization was canceled.</exception>
    internal Gr2BinkArithmeticModel(int maximumValue, int uniqueValues, CancellationToken cancellationToken = default)
    {
        _cancellationToken = cancellationToken;
        CheckCancellation();
        if (maximumValue is < 0 or > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(maximumValue));
        if (uniqueValues is < 1 or > MaximumAlphabet)
            throw new ArgumentOutOfRangeException(nameof(uniqueValues));
        _uniqueCount = uniqueValues;
        var countsSize = (uniqueValues + 5) & ~3;
        _singleCounts = new ushort[countsSize];
        _values = new ushort[countsSize];
        InitializeBands(uniqueValues + 1);
        Update(0, 0x0003_0003);
    }

    /// <summary>Decodes an existing literal or returns an escape token requiring one caller-provided literal.</summary>
    /// <param name="decoder">The shared arithmetic stream, whose cancellation token also applies to model operations.</param>
    /// <returns>An unsigned sixteen-bit literal or a negative token accepted by <see cref="SetDecompressed"/>.</returns>
    /// <exception cref="ArgumentNullException">The decoder is null.</exception>
    /// <exception cref="InvalidOperationException">The previous escaped literal has not been supplied.</exception>
    /// <exception cref="InvalidDataException">The encoded symbol or arithmetic input is invalid or incomplete.</exception>
    /// <exception cref="OperationCanceledException">The model or source operation was canceled.</exception>
    public int Decompress(IGr2BinkRangeDecoder decoder)
    {
        ArgumentNullException.ThrowIfNull(decoder);
        _sourceDecoder = decoder;
        CheckCancellation();
        if (_pendingEscapeSlot != 0)
            throw new InvalidOperationException("The preceding Granny Bink escape requires its decoded literal.");
        if (_cumulativeCounts[15] >= RescaleTrigger)
            Rescale();
        var total = _cumulativeCounts[15];
        if (total == 0)
            throw new InvalidDataException("The Granny Bink arithmetic model has no symbol frequency.");
        var offset = decoder.Get(total);
        var (index, slotLow) = Search(offset);
        decoder.Remove(slotLow, _singleCounts[index], total);
        _singleCounts[index] = unchecked((ushort)(_singleCounts[index] + 1));
        if (index != 0)
            return _values[index];
        if (_singlesLength >= _uniqueCount)
            throw new InvalidDataException("The Granny Bink escape exceeds the admitted alphabet.");
        _singlesLength++;
        Update(_singlesLength, 0x0002_0002);
        if (_singlesLength == _uniqueCount)
        {
            var escapeCount = _singleCounts[0];
            var negativeLow = unchecked((uint)-escapeCount) & 0xffff;
            var negativeHigh = (unchecked((uint)(-escapeCount - 1)) & 0xffff) << 16;
            Update(0, negativeHigh | negativeLow);
        }
        _pendingEscapeSlot = _singlesLength;
        return ~_pendingEscapeSlot;
    }

    /// <summary>Distinguishes negative escape tokens from unsigned sixteen-bit literal values.</summary>
    /// <param name="value">The result returned by <see cref="Decompress"/>.</param>
    /// <returns>True when the caller must decode and supply a new literal.</returns>
    internal static bool WasEscaped(int value) => value < 0;

    /// <summary>Fills the currently pending escape slot without changing its learned frequency.</summary>
    /// <param name="escaped">The pending negative token returned by this model.</param>
    /// <param name="value">The decoded unsigned sixteen-bit literal.</param>
    /// <exception cref="ArgumentException">The token does not identify this model's pending escape slot.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The literal is not an unsigned sixteen-bit value.</exception>
    /// <exception cref="OperationCanceledException">The model or latest source operation was canceled.</exception>
    public void SetDecompressed(int escaped, int value)
    {
        CheckCancellation();
        if (escaped >= 0 || _pendingEscapeSlot == 0 || ~escaped != _pendingEscapeSlot)
            throw new ArgumentException("The token must identify the pending Granny Bink escape.", nameof(escaped));
        if (value is < 0 or > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(value));
        _values[_pendingEscapeSlot] = (ushort)value;
        _pendingEscapeSlot = 0;
    }

    /// <summary>Checks cancellation associated with this model and its latest arithmetic source.</summary>
    /// <exception cref="OperationCanceledException">Either operation was canceled.</exception>
    private void CheckCancellation()
    {
        _cancellationToken.ThrowIfCancellationRequested();
        _sourceDecoder?.ThrowIfCancellationRequested();
    }

    /// <summary>Selects the power-of-two band width minimizing the largest terminal band.</summary>
    /// <param name="symbolCount">The bounded symbol count including the escape slot.</param>
    private void InitializeBands(int symbolCount)
    {
        CheckCancellation();
        if (symbolCount < 6)
        {
            _bucketSize = 0;
            _shiftDepth = 15;
            _bandBoundary = 0;
            return;
        }
        var bestShift = 0;
        var bestLeftover = int.MaxValue;
        for (var shift = 0; shift < 16; shift++)
        {
            CheckCancellation();
            var bucketSize = 1 << shift;
            var bucketCount = Math.Min((bucketSize + symbolCount - 1) / bucketSize, 16);
            var leftover = Math.Max(symbolCount - (bucketCount - 1) * bucketSize, bucketSize);
            if (leftover < bestLeftover)
            {
                bestShift = shift;
                bestLeftover = leftover;
            }
            if (bucketSize > symbolCount)
                break;
        }
        _bucketSize = (1 << bestShift) & 0xffff;
        _shiftDepth = bestShift;
        _bandBoundary = (15 * _bucketSize) & 0xffff;
    }

    /// <summary>Applies a packed frequency adjustment, retaining carries between adjacent sixteen-bit bands.</summary>
    /// <param name="index">The existing or newly admitted symbol slot.</param>
    /// <param name="adjustment">The paired unsigned frequency adjustment with intentional thirty-two-bit wrapping.</param>
    private void Update(int index, uint adjustment)
    {
        CheckCancellation();
        var low = adjustment & 0xffff;
        if (index >= _bandBoundary)
        {
            _cumulativeCounts[15] = unchecked((ushort)(_cumulativeCounts[15] + low));
            _singleCounts[index] = unchecked((ushort)(_singleCounts[index] + low));
            return;
        }
        var band = index >> _shiftDepth;
        if ((band & 1) != 0)
        {
            _cumulativeCounts[band] = unchecked((ushort)(_cumulativeCounts[band] + low));
            band++;
        }
        for (var pair = band >> 1; pair <= 7; pair++)
        {
            CheckCancellation();
            var first = pair * 2;
            var packed = ((uint)_cumulativeCounts[first + 1] << 16) | _cumulativeCounts[first];
            packed = unchecked(packed + adjustment);
            _cumulativeCounts[first] = unchecked((ushort)packed);
            _cumulativeCounts[first + 1] = (ushort)(packed >> 16);
        }
        _singleCounts[index] = unchecked((ushort)(_singleCounts[index] + low));
    }

    /// <summary>Finds the encoded symbol using old cumulative counts, then increments its containing bands.</summary>
    /// <param name="offset">The admitted offset in the current total frequency.</param>
    /// <returns>The selected slot and its cumulative lower frequency before the update.</returns>
    /// <exception cref="InvalidDataException">No admitted symbol contains the supplied offset.</exception>
    private (int Index, int Low) Search(int offset)
    {
        CheckCancellation();
        var bucket = 0;
        var low = 0;
        if (offset >= _cumulativeCounts[7])
        {
            low = _cumulativeCounts[7];
            bucket = 8;
        }
        if (offset >= _cumulativeCounts[bucket + 3])
        {
            low = _cumulativeCounts[bucket + 3];
            bucket += 4;
        }
        if (offset >= _cumulativeCounts[bucket + 1])
        {
            low = _cumulativeCounts[bucket + 1];
            bucket += 2;
        }
        if (offset >= _cumulativeCounts[bucket])
        {
            low = _cumulativeCounts[bucket];
            bucket++;
        }
        for (var band = bucket; band < 16; band++)
            _cumulativeCounts[band] = unchecked((ushort)(_cumulativeCounts[band] + 1));
        var end = Math.Min(_singleCounts.Length, _uniqueCount + 1);
        for (var index = bucket * _bucketSize; index < end; index++)
        {
            CheckCancellation();
            var high = (low + _singleCounts[index]) & 0xffff;
            if (offset < high)
                return (index, low);
            low = high;
        }
        throw new InvalidDataException("The Granny Bink arithmetic offset does not identify an admitted symbol.");
    }

    /// <summary>Halves frequencies, removes rare symbols, and restores escape and cumulative-band counts.</summary>
    private void Rescale()
    {
        CheckCancellation();
        InitializeBands(_singlesLength + 1);
        Span<uint> scratch = stackalloc uint[16];
        scratch.Clear();
        _singleCounts[0] >>= 1;
        scratch[BucketFor(0)] = _singleCounts[0];
        var maximum = 0;
        var maximumIndex = 0;
        for (var index = 1; index <= _singlesLength; index++)
        {
            CheckCancellation();
            while (_singleCounts[index] <= 1)
            {
                CheckCancellation();
                if (index >= _singlesLength)
                {
                    _singleCounts[index] = 0;
                    _singlesLength--;
                    break;
                }
                _singleCounts[index] = _singleCounts[_singlesLength];
                _singleCounts[_singlesLength] = 0;
                _values[index] = _values[_singlesLength];
                _singlesLength--;
            }
            if (index > _singlesLength)
                break;
            _singleCounts[index] >>= 1;
            var frequency = _singleCounts[index];
            if (frequency > maximum)
            {
                maximum = frequency;
                maximumIndex = index;
            }
            var bucket = BucketFor(index);
            scratch[bucket] = unchecked(scratch[bucket] + frequency);
        }
        if (maximum > 0)
            MoveMaximumToBandStart(maximumIndex, scratch);
        RebuildCumulativeCounts(scratch);
    }

    /// <summary>Returns the frequency band containing a symbol slot, including the degenerate single-band layout.</summary>
    /// <param name="index">The symbol slot.</param>
    /// <returns>A band index in zero through fifteen.</returns>
    private int BucketFor(int index) => index >= _bandBoundary ? 15 : index >> _shiftDepth;

    /// <summary>Moves the largest retained frequency to the final band's start while preserving band sums.</summary>
    /// <param name="maximumIndex">The slot containing the largest retained symbol frequency.</param>
    /// <param name="scratch">The sixteen mutable band sums, borrowed for this operation.</param>
    private void MoveMaximumToBandStart(int maximumIndex, Span<uint> scratch)
    {
        CheckCancellation();
        var target = _singlesLength >= _bandBoundary
            ? _bandBoundary
            : (_singlesLength >> _shiftDepth) << _shiftDepth;
        if (target == 0)
            target = 1;
        if (maximumIndex == target)
            return;
        var targetFrequency = _singleCounts[target];
        var maximumFrequency = _singleCounts[maximumIndex];
        var delta = maximumFrequency - targetFrequency;
        var targetBucket = BucketFor(target);
        var maximumBucket = BucketFor(maximumIndex);
        scratch[targetBucket] = unchecked(scratch[targetBucket] + (uint)delta);
        scratch[maximumBucket] = unchecked(scratch[maximumBucket] - (uint)delta);
        _singleCounts[target] = maximumFrequency;
        _singleCounts[maximumIndex] = targetFrequency;
        (_values[target], _values[maximumIndex]) = (_values[maximumIndex], _values[target]);
    }

    /// <summary>Restores an available escape when necessary and emits the wrapped cumulative sums.</summary>
    /// <param name="scratch">The sixteen mutable band sums, borrowed for this operation.</param>
    private void RebuildCumulativeCounts(Span<uint> scratch)
    {
        CheckCancellation();
        if (_singlesLength != _uniqueCount && _singleCounts[0] == 0)
        {
            _singleCounts[0] = 2;
            var bucket = BucketFor(0);
            scratch[bucket] = unchecked(scratch[bucket] + 2);
        }
        uint cumulative = 0;
        for (var bucket = 0; bucket < 16; bucket++)
        {
            CheckCancellation();
            cumulative = unchecked(cumulative + scratch[bucket]) & 0xffff;
            _cumulativeCounts[bucket] = (ushort)cumulative;
        }
    }
}
