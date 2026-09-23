namespace AweMultitool.Core.Formats.Script;

/// <summary>A decoded script or dialogue table.</summary>
public sealed class ScriptTable
{
    /// <summary>The name this table was parsed under, for error messages.</summary>
    public required string Name { get; init; }

    /// <summary>Every line, in file order.</summary>
    public required IReadOnlyList<ScriptLine> Lines { get; init; }

    /// <summary>Which shape the content takes. Derived after parsing; it never affects the parse.</summary>
    public required ScriptTableKind Kind { get; init; }

    /// <summary>
    ///     Bytes consumed. Equal to the file length for a well-formed table, and the format's only
    ///     integrity check — see the class remarks on <see cref="ScriptTableFile" />.
    /// </summary>
    public required int BytesConsumed { get; init; }

    /// <summary>True for the five shipped tables that declare no lines at all.</summary>
    public bool IsEmpty => Lines.Count == 0;

    /// <summary>Rejoins the lines with newlines, which is the file as the game reads it.</summary>
    public string ToText()
    {
        return string.Join('\n', Lines.Select(line => line.Text));
    }
}