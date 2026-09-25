namespace AweMultitool.Core.Formats.Gen4;

/// <summary>Preserves generation-4 LF-only line boundaries for already decoded definition and script text.</summary>
internal static class Gen4TextLines
{
    /// <summary>Enumerates one line slice at a time without a whole-input split array or treating lone CR as a delimiter.</summary>
    /// <param name="text">The already-owned, nonnull decoded source text.</param>
    /// <returns>Each source line, including the final empty line after a trailing LF.</returns>
    internal static IEnumerable<string> Enumerate(string text)
    {
        var start = 0;
        while (true)
        {
            var end = text.IndexOf('\n', start);
            if (end < 0)
            {
                yield return text[start..];
                yield break;
            }
            yield return text[start..end];
            start = end + 1;
        }
    }
}
