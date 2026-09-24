// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Level;

/// <summary>Reads one declared GAM window from a borrowed readable stream without seeking or querying its position.</summary>
internal sealed class GamStreamInput : IGamInput
{
    private const int MaximumReadBytes = 16 * 1024;
    private readonly Stream _source;
    private readonly string _name;
    private readonly CancellationToken _token;
    private int _position;

    /// <summary>Retains the admitted window and borrowed source at its current position without reading bytes.</summary>
    /// <param name="source">The caller-owned readable stream, which may be nonseekable.</param>
    /// <param name="length">The nonnegative byte extent already admitted by the parser.</param>
    /// <param name="name">The original input label used in range failures.</param>
    /// <param name="token">Cancels before allocation and before and after every bounded read.</param>
    /// <exception cref="ArgumentNullException">The stream or diagnostic name is null.</exception>
    /// <exception cref="ArgumentException">The stream is not readable.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The admitted length is negative.</exception>
    /// <exception cref="OperationCanceledException">The parsing lifetime is already canceled.</exception>
    internal GamStreamInput(Stream source, int length, string name, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        token.ThrowIfCancellationRequested();
        if (!source.CanRead) throw new ArgumentException("The GAM input stream must be readable.", nameof(source));
        _source = source;
        Length = length;
        _name = name;
        _token = token;
    }

    /// <summary>The declared window extent, independent of any stream Length property.</summary>
    public int Length { get; }

    /// <summary>The bytes consumed relative to the stream's position when this reader was created.</summary>
    public int Position => _position;

    /// <summary>Fills an admitted temporary range through bounded reads, including streams that return short chunks.</summary>
    /// <param name="destination">The complete caller-owned buffer to fill without retaining it.</param>
    /// <param name="what">The original parser context used for truncation errors.</param>
    /// <exception cref="InvalidDataException">The range is absent or the stream ends before supplying the declared bytes.</exception>
    /// <exception cref="IOException">The borrowed stream fails while reading.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is observed before or after a read.</exception>
    /// <remarks>Each consumed chunk advances Position even when post-read cancellation interrupts the operation.
    /// Neither successful nor failed reads seek, restore, close or otherwise acquire ownership of the input.</remarks>
    public void Read(scoped Span<byte> destination, string what)
    {
        Require(destination.Length, what);
        var start = _position;
        var filled = 0;
        while (filled < destination.Length)
        {
            _token.ThrowIfCancellationRequested();
            var count = Math.Min(MaximumReadBytes, destination.Length - filled);
            var read = _source.Read(destination.Slice(filled, count));
            if (read > 0)
            {
                _position += read;
                filled += read;
            }
            _token.ThrowIfCancellationRequested();
            if (read <= 0)
                throw new InvalidDataException(
                    $"'{_name}': {what} needs {destination.Length} bytes at {start} but the file is {_position} bytes.");
        }
        _token.ThrowIfCancellationRequested();
    }

    /// <summary>Allocates and fills an owned property payload only after checking its entire declared range.</summary>
    /// <param name="count">The nonnegative exact property byte count.</param>
    /// <param name="what">The original property context used for truncation errors.</param>
    /// <returns>The complete original bytes, independently owned by the parser result.</returns>
    /// <exception cref="InvalidDataException">The range is negative, outside the window or prematurely truncated.</exception>
    /// <exception cref="IOException">The borrowed stream fails while reading.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is observed before allocation or during bounded reads.</exception>
    public byte[] ReadOwned(int count, string what)
    {
        Require(count, what);
        var result = count == 0 ? Array.Empty<byte>() : new byte[count];
        Read(result, what);
        return result;
    }

    /// <summary>Checks cancellation and complete window bounds before allocating a property or requesting source bytes.</summary>
    /// <param name="count">The exact requested nonnegative byte count.</param>
    /// <param name="what">The original diagnostic range description.</param>
    /// <exception cref="InvalidDataException">The requested range is outside the declared input window.</exception>
    /// <exception cref="OperationCanceledException">The parsing lifetime is canceled.</exception>
    private void Require(int count, string what)
    {
        _token.ThrowIfCancellationRequested();
        if (count < 0 || count > Length - _position)
            throw new InvalidDataException(
                $"'{_name}': {what} needs {count} bytes at {_position} but the file is {Length} bytes.");
    }
}
