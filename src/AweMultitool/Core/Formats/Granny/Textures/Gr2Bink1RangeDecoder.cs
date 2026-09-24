// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Granny.Textures;

/// <summary>Reads the byte-normalized range coding used by Granny Bink1 texture planes.</summary>
/// <remarks>The exact arithmetic payload is borrowed without copying or synthetic padding. Instances are
/// sequential and must be discarded after cancellation or malformed input.</remarks>
internal sealed class Gr2Bink1RangeDecoder : IGr2BinkRangeDecoder
{
    private const uint NormalizationThreshold = 0x0080_0000;
    private readonly ReadOnlyMemory<byte> _encoded;
    private readonly CancellationToken _cancellationToken;
    private int _position;
    private uint _code;
    private uint _range = 0x80;
    private uint _carry;

    /// <summary>Reads the initial seven-bit code and retains the byte's final bit for normalization.</summary>
    /// <param name="encoded">The exact stored arithmetic stream, retained for this decoder's lifetime.</param>
    /// <param name="cancellationToken">Cancellation checked before every operation and byte refill.</param>
    /// <exception cref="InvalidDataException">The arithmetic stream is empty.</exception>
    /// <exception cref="OperationCanceledException">Initialization was canceled.</exception>
    internal Gr2Bink1RangeDecoder(ReadOnlyMemory<byte> encoded, CancellationToken cancellationToken)
    {
        _encoded = encoded;
        _cancellationToken = cancellationToken;
        var first = ReadByte();
        _code = (uint)first >> 1;
        _carry = (uint)first & 1;
    }

    /// <summary>Checks the cancellation token associated with the borrowed arithmetic payload.</summary>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    public void ThrowIfCancellationRequested() => _cancellationToken.ThrowIfCancellationRequested();

    /// <summary>Returns the cumulative-frequency offset containing the current code without consuming a symbol.</summary>
    /// <param name="scale">The positive total frequency.</param>
    /// <returns>An offset between zero and scale minus one, including the final division-remainder bucket.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The scale is not positive.</exception>
    /// <exception cref="InvalidDataException">The stream is truncated or cannot represent the requested scale.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    public int Get(int scale)
    {
        var unit = GetUnit(scale);
        return (int)Math.Min(_code / unit, (uint)(scale - 1));
    }

    /// <summary>Consumes one cumulative interval, retaining division remainder only for the final bucket.</summary>
    /// <param name="low">The nonnegative cumulative frequency below the selected symbol.</param>
    /// <param name="count">The selected symbol's positive frequency.</param>
    /// <param name="scale">The positive original total frequency.</param>
    /// <exception cref="ArgumentOutOfRangeException">The requested interval lies outside its frequency total.</exception>
    /// <exception cref="InvalidDataException">Input is truncated or the current code is outside the selected interval.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    public void Remove(int low, int count, int scale)
    {
        ThrowIfCancellationRequested();
        if (scale <= 0 || low < 0 || count <= 0 || (long)low + count > scale)
            throw new ArgumentOutOfRangeException(nameof(count), "The arithmetic interval must be positive and within its scale.");
        var unit = GetUnit(scale);
        var lowOffset = unit * (uint)low;
        var nextRange = (long)low + count < scale ? unit * (uint)count : _range - lowOffset;
        if (_code < lowOffset || _code - lowOffset >= nextRange)
            throw new InvalidDataException("The Granny Bink1 code lies outside its selected arithmetic interval.");
        _code -= lowOffset;
        _range = nextRange;
    }

    /// <summary>Reads and consumes one uniformly distributed value without discarding the last bucket's remainder.</summary>
    /// <param name="scale">The positive exclusive upper bound of the decoded value.</param>
    /// <returns>A value between zero and scale minus one.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The scale is not positive.</exception>
    /// <exception cref="InvalidDataException">The arithmetic stream is truncated or inconsistent.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    public int GetValue(int scale)
    {
        var value = Get(scale);
        Remove(value, 1, scale);
        return value;
    }

    /// <summary>Normalizes the current range and computes the common integer width for the requested frequency total.</summary>
    /// <param name="scale">The positive total frequency.</param>
    /// <returns>A nonzero range width for one frequency unit.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The scale is not positive.</exception>
    /// <exception cref="InvalidDataException">The input ends or the scale exceeds the normalized coding range.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    private uint GetUnit(int scale)
    {
        ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);
        Normalize();
        var unit = _range / (uint)scale;
        if (unit == 0)
            throw new InvalidDataException("The Granny Bink1 frequency scale exceeds its arithmetic range.");
        return unit;
    }

    /// <summary>Refills whole stored bytes while carrying the preceding byte's low bit into the next code word.</summary>
    /// <exception cref="InvalidDataException">The current state is inconsistent or a required byte is absent.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    private void Normalize()
    {
        if (_range == 0 || _code >= _range)
            throw new InvalidDataException("The Granny Bink1 arithmetic state is inconsistent.");
        while (_range <= NormalizationThreshold)
        {
            var next = ReadByte();
            _code = ((_code * 2 + _carry) << 7) | ((uint)next >> 1);
            _range <<= 8;
            _carry = (uint)next & 1;
        }
    }

    /// <summary>Reads one byte from the exact payload without consuming another plane or synthesizing padding.</summary>
    /// <returns>The next stored byte.</returns>
    /// <exception cref="InvalidDataException">No stored byte remains.</exception>
    /// <exception cref="OperationCanceledException">The source operation was canceled.</exception>
    private byte ReadByte()
    {
        ThrowIfCancellationRequested();
        if (_position >= _encoded.Length)
            throw new InvalidDataException("The Granny Bink1 arithmetic stream ended during a byte refill.");
        return _encoded.Span[_position++];
    }
}
