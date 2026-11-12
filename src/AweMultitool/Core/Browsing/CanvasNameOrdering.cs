namespace AweMultitool.Core.Browsing;

/// <summary>Extracts the numeric suffix used to order canvas animation frames.</summary>
internal static class CanvasNameOrdering
{
    /// <summary>Splits a trailing decimal number in linear time without a backtracking expression.</summary>
    /// <param name="name">The unchanged canvas name from its source.</param>
    /// <returns>The prefix and parsed number, or the original name and minus one when no suffix parses.</returns>
    /// <remarks>
    /// Preserves the previous expression's Unicode decimal-digit classification, rejection of an internal
    /// newline, and allowance for one final newline. Numeric conversion retains the current culture and
    /// Int64 overflow behavior; names that cannot be converted retain their ordinal sort key.
    /// </remarks>
    /// <exception cref="ArgumentNullException">The name is null.</exception>
    internal static (string Stem, long Number) SplitTrailingNumber(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var end = name.Length;
        if (end > 0 && name[end - 1] == '\n')
        {
            end--;
        }

        if (name.AsSpan(0, end).Contains('\n'))
        {
            return (name, -1);
        }

        var start = end;
        while (start > 0 && char.IsDigit(name[start - 1]))
        {
            start--;
        }

        return start < end && long.TryParse(name.AsSpan(start, end - start), out var number)
            ? (name[..start], number)
            : (name, -1);
    }
}
