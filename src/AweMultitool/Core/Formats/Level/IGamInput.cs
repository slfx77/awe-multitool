// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Level;

/// <summary>Supplies one bounded GAM input window without making format parsing depend on its storage.</summary>
internal interface IGamInput
{
    /// <summary>The declared byte extent of this input window.</summary>
    int Length { get; }
    /// <summary>The consumed offset relative to the input window's beginning.</summary>
    int Position { get; }

    /// <summary>Fills a temporary parsing buffer without retaining it or reading beyond this input window.</summary>
    /// <param name="destination">A borrowed buffer, never captured by the input.</param>
    /// <param name="what">The original format context used when reporting an incomplete range.</param>
    /// <exception cref="InvalidDataException">The requested range is absent or the input ends before its declared extent.</exception>
    /// <exception cref="OperationCanceledException">The parsing lifetime is canceled.</exception>
    void Read(scoped Span<byte> destination, string what);

    /// <summary>Returns an independently owned property payload after checking its declared range and cancellation.</summary>
    /// <param name="count">The exact nonnegative payload length.</param>
    /// <param name="what">The original property context used in truncation errors.</param>
    /// <returns>Exactly the requested original bytes, never a slice retained from the caller.</returns>
    byte[] ReadOwned(int count, string what);
}
