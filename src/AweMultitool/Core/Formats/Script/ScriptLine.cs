namespace AweMultitool.Core.Formats.Script;

/// <summary>One decoded line of a script table.</summary>
public sealed class ScriptLine
{
    /// <summary>Position in the table, from zero.</summary>
    public required int Index { get; init; }

    /// <summary>The line's text, decoded and with its trailing newline removed.</summary>
    public required string Text { get; init; }

    /// <summary>
    ///     <see cref="Text" /> split on tabs. A single element when the line has no tab, which is every
    ///     line in the generation-3 games — they moved to space-separated arguments.
    /// </summary>
    public required IReadOnlyList<string> Fields { get; init; }

    /// <summary>The line's length as the table declares it, before decoding.</summary>
    public required int ByteCount { get; init; }

    /// <summary>
    ///     Whether the stored bytes ended with a newline. Most do; a handful of last lines do not, and
    ///     the distinction is kept so a round trip can reproduce the file.
    /// </summary>
    public required bool EndsWithNewLine { get; init; }
}