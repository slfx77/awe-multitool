using AweMultitool.Core.Formats.Level;

namespace AweMultitool.Core.Browsing;

/// <summary>The existing entity-script catalog and decoded later-generation tables for one opened root.</summary>
/// <param name="Catalog">Generation-one entity wiring and its existing per-file failures.</param>
/// <param name="Tables">Supported script-table occurrences in the retained browser's stable filename order.</param>
public sealed record ScriptBrowserCatalogResult(GamScriptCatalog Catalog, IReadOnlyList<ScriptTableSource> Tables);
