using AweMultitool.Core.Formats.Script;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Browsing;

/// <summary>A decoded table bound to the original path and raw-byte identity read during catalog discovery.</summary>
/// <param name="Path">The original source occurrence used for export and verified dialogue matching.</param>
/// <param name="Table">The fully decoded script or dialogue table.</param>
/// <param name="Sha256">Lowercase SHA-256 of the exact encoded bytes that produced the table.</param>
public sealed record ScriptTableSource(string Path, ScriptTable Table, string Sha256)
{
    /// <summary>The exact archive member identity, or null for a loose file.</summary>
    public AssetReference? ArchiveEntry { get; init; }
}
