using AweMultitool.Core.Formats.Level;

namespace AweMultitool.Core.Browsing;

/// <summary>The existing entity-script catalog and decoded later-generation tables for one opened root.</summary>
/// <param name="Catalog">Generation-one entity wiring and its existing per-file failures.</param>
/// <param name="Tables">Supported script-table occurrences in the retained browser's stable filename order.</param>
public sealed record ScriptBrowserCatalogResult(GamScriptCatalog Catalog, IReadOnlyList<ScriptTableSource> Tables)
{
    /// <summary>Captures Gen4 text results without changing the existing entity and line-table constructor contract.</summary>
    /// <param name="catalog">The original entity-script catalog, including its existing failures.</param>
    /// <param name="tables">The original decoded line-table occurrences and hashes.</param>
    /// <param name="textFiles">Decoded definitions and recognized scripts in original-path order.</param>
    /// <param name="textFailures">Expected discovery and read failures with their original paths.</param>
    /// <exception cref="ArgumentNullException">Either new result collection is null.</exception>
    public ScriptBrowserCatalogResult(GamScriptCatalog catalog, IReadOnlyList<ScriptTableSource> tables,
        IReadOnlyList<Gen4TextSource> textFiles, IReadOnlyList<Gen4TextFailure> textFailures) : this(catalog, tables)
    {
        ArgumentNullException.ThrowIfNull(textFiles);
        ArgumentNullException.ThrowIfNull(textFailures);
        TextFiles = Array.AsReadOnly(textFiles.ToArray());
        TextFailures = Array.AsReadOnly(textFailures.ToArray());
    }

    /// <summary>All parsed definitions and recognized nonempty scripts, preserving distinct original path occurrences.</summary>
    public IReadOnlyList<Gen4TextSource> TextFiles { get; } = [];

    /// <summary>Expected text discovery failures; prose and empty scripts are exclusions rather than failures.</summary>
    public IReadOnlyList<Gen4TextFailure> TextFailures { get; } = [];

    /// <summary>Headed plain-text dialogue found by the Gen4 discovery pass.</summary>
    public IReadOnlyList<ScriptTableSource> PlainTextDialogue { get; init; } = [];

    /// <summary>Number of source files examined by the existing readers.</summary>
    public int FilesExamined { get; init; }

    /// <summary>Table candidates that could not be opened or read. Unrecognized formats remain excluded.</summary>
    public int UnreadableTableFiles { get; init; }

    /// <summary>Unreadable level and table files, plus the text reader's discovery and read failures.</summary>
    public int UnreadableFiles => Catalog.Failures.Count + UnreadableTableFiles + TextFailures.Count;
}
