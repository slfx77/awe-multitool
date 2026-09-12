using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;

namespace AweMultitool;

/// <summary>A <c>.gam</c> level in the Scripts tab's file list.</summary>
internal sealed class ScriptFileRow : ListRow
{
    public required GamScriptLevel Entry { get; init; }
}

/// <summary>A decoded script or dialogue table in the Scripts tab's file list.</summary>
internal sealed class ScriptTableRow : ListRow
{
    public required string Path { get; init; }

    public required ScriptTable Table { get; init; }

    public required string Sha256 { get; init; }

    public override string Badge => Table.Kind == ScriptTableKind.Dialogue ? "dialogue" : "";
}

/// <summary>One placed entity in the objects list.</summary>
internal sealed class ScriptObjectRow : ListRow
{
    /// <summary>Position in the level's object array, which is how links address entities.</summary>
    public required int Index { get; init; }

    public required GamObject Entity { get; init; }

    /// <summary>
    ///     Whether the row survives a filter. Property names and values are searched as well as the tag
    ///     and class, so typing <c>ToggleObject</c> or a target's tag finds every entity that wires it.
    /// </summary>
    public bool Matches(string filter) =>
        DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
        Summary.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
        Entity.Properties.Any(property =>
            property.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
            property.Display().Contains(filter, StringComparison.OrdinalIgnoreCase));
}

/// <summary>One decoded line in the lines list.</summary>
internal sealed class ScriptLineRow : ListRow
{
    public required ScriptLine Line { get; init; }
}
