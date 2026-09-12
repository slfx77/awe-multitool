namespace AweMultitool.Core.Formats.Script;

/// <summary>One row of a conversation table.</summary>
public sealed class DialogueRow
{
    /// <summary>Position in the table, from zero, not counting the header row.</summary>
    public required int Index { get; init; }

    /// <summary>The row's tab-separated fields, exactly as many as it actually has.</summary>
    public required IReadOnlyList<string> Fields { get; init; }

    /// <summary>Which scene the line belongs to.</summary>
    public string Scene { get; init; } = "";

    /// <summary>Who says it.</summary>
    public string Speaker { get; init; } = "";

    /// <summary>What they say.</summary>
    public string Line { get; init; } = "";

    /// <summary>The field at <paramref name="column" />, or empty when the row is shorter than that.</summary>
    public string Field(int column)
    {
        return column >= 0 && column < Fields.Count ? Fields[column] : "";
    }
}