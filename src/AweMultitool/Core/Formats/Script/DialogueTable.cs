namespace AweMultitool.Core.Formats.Script;

/// <summary>One row of a conversation table.</summary>
public sealed class DialogueRow
{
    /// <summary>Position in the table, from zero, not counting the header row.</summary>
    public required int Index { get; init; }

    /// <summary>The row's tab-separated fields, exactly as many as it actually has.</summary>
    public required IReadOnlyList<string> Fields { get; init; }

    /// <summary>The field at <paramref name="column"/>, or empty when the row is shorter than that.</summary>
    public string Field(int column) =>
        column >= 0 && column < Fields.Count ? Fields[column] : "";

    /// <summary>Which scene the line belongs to.</summary>
    public string Scene { get; init; } = "";

    /// <summary>Who says it.</summary>
    public string Speaker { get; init; } = "";

    /// <summary>What they say.</summary>
    public string Line { get; init; } = "";
}

/// <summary>
/// The conversation view of a script table: a header row naming the columns, then one row per line
/// of dialogue.
/// </summary>
/// <remarks>
/// <para>Specification and evidence trail: <c>docs/formats/awe-script-tables.md</c>.</para>
/// <para>
/// This sits above <see cref="ScriptTableFile"/> rather than inside it, and takes text rather than
/// bytes, because the same table reaches the tool two different ways. The generation-2 and
/// generation-3 games store it obfuscated inside a line table; <i>Nighty Nightmare</i> ships
/// <c>dialogue.txt</c>, which is the identical schema as plain text with no container and no
/// obfuscation. Parsing from text covers both, so the tool reads dialogue from six games rather than
/// five without a second reader.
/// </para>
/// <para>
/// <b>Columns are discovered, never assumed.</b> Four different header rows appear across the 258
/// tables that carry one — 247 with eleven columns, ten with ten, one with thirteen, and the last
/// column spelled <c>Stage Directions</c> in 150 files and <c>Stage Direction</c> in 97. Rows are
/// ragged against their own header too, so a field past the end of a row reads as empty rather than
/// throwing.
/// </para>
/// <para>
/// Quotation marks are content, not syntax. There is no escaping mechanism — the delimiter is a tab,
/// which never appears inside a field — and the quotes that surround some lines and not others are
/// the writers' own convention for speech. Stripping them would discard information that cannot be
/// put back.
/// </para>
/// </remarks>
public sealed class DialogueTable
{
    private const string HeaderPrefix = "Scene\tConver.";

    private DialogueTable(string name, IReadOnlyList<string> columns, IReadOnlyList<DialogueRow> rows)
    {
        Name = name;
        Columns = columns;
        Rows = rows;
    }

    /// <summary>The name this table was parsed under.</summary>
    public string Name { get; }

    /// <summary>The column names, read from the header row.</summary>
    public IReadOnlyList<string> Columns { get; }

    /// <summary>Every row after the header, in file order.</summary>
    public IReadOnlyList<DialogueRow> Rows { get; }

    /// <summary>Whether <paramref name="text"/> opens with a dialogue header row.</summary>
    public static bool IsDialogue(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.StartsWith(HeaderPrefix, StringComparison.Ordinal);
    }

    /// <summary>Reads a conversation table from tab-separated text.</summary>
    /// <exception cref="InvalidDataException">The first line is not a dialogue header row.</exception>
    public static DialogueTable Parse(string text, string name = "dialogue")
    {
        ArgumentNullException.ThrowIfNull(text);

        var lines = text.Split('\n');
        if (lines.Length == 0 || !IsDialogue(lines[0]))
        {
            throw new InvalidDataException(
                $"'{name}': does not start with a dialogue header row ('Scene', tab, 'Conver.').");
        }

        var columns = lines[0].TrimEnd('\r').Split('\t');
        var scene = IndexOf(columns, "Scene");
        var speaker = IndexOf(columns, "Speaker");
        var line = IndexOf(columns, "Line");

        var rows = new List<DialogueRow>(lines.Length - 1);
        for (var i = 1; i < lines.Length; i++)
        {
            // A file that ends in a newline splits to a final empty element, which is not a row.
            if (lines[i].Length == 0)
            {
                continue;
            }

            var fields = lines[i].TrimEnd('\r').Split('\t');
            rows.Add(new DialogueRow
            {
                Index = rows.Count,
                Fields = fields,
                Scene = At(fields, scene),
                Speaker = At(fields, speaker),
                Line = At(fields, line),
            });
        }

        return new DialogueTable(name, columns, rows);
    }

    /// <summary>Reads the conversation view of an already-decoded script table.</summary>
    public static DialogueTable FromScript(ScriptTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return Parse(table.ToText(), table.Name);
    }

    /// <summary>
    /// The column named <paramref name="columnName"/>, or -1 when this table has no such column.
    /// </summary>
    /// <remarks>
    /// Matched case-insensitively and trimmed, and singular and plural are treated as the same name,
    /// because the corpus spells the last column both <c>Stage Direction</c> and
    /// <c>Stage Directions</c>.
    /// </remarks>
    public int IndexOf(string columnName) => IndexOf(Columns, columnName);

    private static int IndexOf(IReadOnlyList<string> columns, string columnName)
    {
        for (var i = 0; i < columns.Count; i++)
        {
            var candidate = columns[i].Trim();
            if (string.Equals(candidate, columnName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(candidate.TrimEnd('s'), columnName.TrimEnd('s'), StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static string At(string[] fields, int column) =>
        column >= 0 && column < fields.Length ? fields[column] : "";
}
