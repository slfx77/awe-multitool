using System.Globalization;

namespace AweMultitool.Core.Localization;

/// <summary>Writes a count with its noun in English: "0 lines", "1 line", "9 lines". Never "line(s)".</summary>
/// <remarks>
///     For the summaries and errors a reader composes as English text. A caption that comes from the string catalog
///     takes its key's <c>.One</c> entry for a count of one.
/// </remarks>
internal static class EnglishCount
{
    /// <summary>Joins a count and the form of its noun that fits it.</summary>
    /// <param name="count">The count, written in invariant digits without grouping.</param>
    /// <param name="one">The words after a count of exactly one, such as "line" or "line consumes".</param>
    /// <param name="many">The words after every other count, such as "lines" or "lines consume".</param>
    /// <returns>The count, a space and the fitting words.</returns>
    internal static string Of(long count, string one, string many)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? one : many)}");
    }
}
