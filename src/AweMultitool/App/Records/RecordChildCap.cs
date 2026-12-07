// SPDX-License-Identifier: 0BSD

namespace AweMultitool.Records;

/// <summary>The arithmetic of the cap on the rows drawn under one expandable record row.</summary>
/// <remarks>
///     The record grid is not virtualized, so a row with many thousands of children would stall the window while
///     every one is built. The first <see cref="MaximumRendered" /> are drawn and a final row states the rest, so
///     nothing is left out without saying so.
/// </remarks>
internal static class RecordChildCap
{
    /// <summary>The most child rows drawn under one expandable row.</summary>
    internal const int MaximumRendered = 1000;

    /// <summary>The final row's text when the host supplies none: {0} is the number not drawn, {1} the number drawn.</summary>
    internal const string DefaultMoreRowsFormat = "… and {0:N0} more (showing first {1:N0})";

    /// <summary>Counts the child rows that are drawn.</summary>
    /// <param name="total">The number of children the row has.</param>
    /// <returns>The total, or the cap when the total is larger.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The total is negative.</exception>
    internal static int Rendered(int total)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        return Math.Min(total, MaximumRendered);
    }

    /// <summary>Counts the child rows that are not drawn.</summary>
    /// <param name="total">The number of children the row has.</param>
    /// <returns>Zero up to the cap, then the number above it.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The total is negative.</exception>
    internal static int Remaining(int total) => total - Rendered(total);

    /// <summary>Writes the final row's text for a list that is longer than the cap.</summary>
    /// <param name="format">The host's composite format ({0} not drawn, {1} drawn), or null or blank for the default.</param>
    /// <param name="total">The number of children the row has.</param>
    /// <param name="provider">The culture of the display language, or null for the current culture.</param>
    /// <returns>The formatted text. A host format that cannot be applied falls back to the default one.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The total is negative.</exception>
    internal static string Describe(string? format, int total, IFormatProvider? provider)
    {
        var rendered = Rendered(total);
        var remaining = total - rendered;
        if (!string.IsNullOrWhiteSpace(format))
        {
            try
            {
                return string.Format(provider, format, remaining, rendered);
            }
            catch (FormatException)
            {
                // A translated format with a broken placeholder must not take the record down; use the default text.
            }
        }

        return string.Format(provider, DefaultMoreRowsFormat, remaining, rendered);
    }
}
