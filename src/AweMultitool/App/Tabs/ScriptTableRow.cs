using AweMultitool.Core.Formats.Script;

namespace AweMultitool;

/// <summary>A decoded script or dialogue table in the Scripts tab's file list.</summary>
internal sealed class ScriptTableRow : ListRow
{
    /// <summary>The original table path used by export and dialogue matching.</summary>
    public required string Path { get; init; }

    /// <summary>The parsed table retained independently of item filtering.</summary>
    public required ScriptTable Table { get; init; }

    /// <summary>The admitted table hash required by verified dialogue matching.</summary>
    public required string Sha256 { get; init; }

    /// <summary>The existing dialogue marker, separate from line-search fields.</summary>
    public override string Badge => Table.Kind == ScriptTableKind.Dialogue ? "dialogue" : "";
}
