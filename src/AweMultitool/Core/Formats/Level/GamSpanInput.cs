// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Level;

/// <summary>Reads one borrowed GAM byte span while tracking only its consumed relative offset.</summary>
internal ref struct GamSpanInput : IGamInput
{
    private readonly ReadOnlySpan<byte> _data;
    private readonly string _name;
    private readonly CancellationToken _token;
    private int _position;

    /// <summary>Retains the caller's span and diagnostic name without copying or interpreting its contents.</summary>
    /// <param name="data">The complete admitted input window, borrowed for this reader's lifetime.</param>
    /// <param name="name">The original input label used in range failures.</param>
    /// <param name="token">Cancels before access, allocation and after copies.</param>
    /// <exception cref="ArgumentNullException">The diagnostic name is null.</exception>
    /// <exception cref="OperationCanceledException">The parsing lifetime is already canceled.</exception>
    internal GamSpanInput(ReadOnlySpan<byte> data, string name, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(name);
        token.ThrowIfCancellationRequested();
        _data = data;
        _name = name;
        _token = token;
        _position = 0;
    }

    /// <summary>The exact admitted span extent.</summary>
    public int Length => _data.Length;

    /// <summary>The consumed offset relative to the span's first byte.</summary>
    public int Position => _position;

    /// <summary>Copies the next complete range into the caller's temporary buffer without retaining it.</summary>
    /// <param name="destination">The exact output range to fill.</param>
    /// <param name="what">The original parser context used for truncation errors.</param>
    /// <exception cref="InvalidDataException">The requested range exceeds the admitted input.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is observed before or after copying.</exception>
    public void Read(scoped Span<byte> destination, string what)
    {
        Require(destination.Length, what);
        _data.Slice(_position, destination.Length).CopyTo(destination);
        _position += destination.Length;
        _token.ThrowIfCancellationRequested();
    }

    /// <summary>Copies an owned property payload only after admitting its complete source range.</summary>
    /// <param name="count">The nonnegative exact payload byte count.</param>
    /// <param name="what">The original property context used for truncation errors.</param>
    /// <returns>Independent bytes with no retained slice of caller storage.</returns>
    /// <exception cref="InvalidDataException">The count is negative or the requested range is absent.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is observed before allocation or after copying.</exception>
    public byte[] ReadOwned(int count, string what)
    {
        Require(count, what);
        var result = count == 0 ? Array.Empty<byte>() : new byte[count];
        Read(result, what);
        return result;
    }

    /// <summary>Checks cancellation and complete range arithmetic before touching or allocating payload storage.</summary>
    /// <param name="count">The exact requested byte count, which must not be negative.</param>
    /// <param name="what">The original diagnostic range description.</param>
    /// <exception cref="InvalidDataException">The requested range is outside this input window.</exception>
    /// <exception cref="OperationCanceledException">The parsing lifetime is canceled.</exception>
    private void Require(int count, string what)
    {
        _token.ThrowIfCancellationRequested();
        if (count < 0 || count > Length - _position)
            throw new InvalidDataException(
                $"'{_name}': {what} needs {count} bytes at {_position} but the file is {Length} bytes.");
    }
}
