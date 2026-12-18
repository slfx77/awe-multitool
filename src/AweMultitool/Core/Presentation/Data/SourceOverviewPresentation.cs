using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Script;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.Core.Presentation.DataTabs;

namespace AweMultitool.Core.Presentation.Data;

internal static class SourceOverviewPresentation
{
    internal static IReadOnlyList<OverviewGroup> Groups(ScriptBrowserCatalogResult source)
    {
        var levels = source.Catalog;
        var dialogue = source.Tables.Count(table => table.Table.Kind == ScriptTableKind.Dialogue);
        var definitions = source.TextFiles.Count(text => text.Definition is not null);
        return
        [
            Group("Levels", Count("LevelFiles", levels.Levels.Count),
                Count("Objects", levels.Levels.Sum(level => (long)level.Level.Objects.Count)),
                Count("Links", levels.Links.Count)),
            Group("Tables", Count("ScriptTables", source.Tables.Count - dialogue), Count("DialogueTables", dialogue)),
            Group("Gen4", Count("Definitions", definitions), Count("Gen4Scripts", source.TextFiles.Count - definitions)),
            new OverviewGroup(Label("Unreadable"), [Count("LevelFiles", levels.Failures.Count),
                Count("TableFiles", source.UnreadableTableFiles), Count("TextFiles", source.TextFailures.Count)], SpansColumns: true)
        ];
    }

    /// <summary>The Overview fact that names what an archive was detected as, such as "OMT archive".</summary>
    /// <param name="kind">The archive family its reader reported.</param>
    /// <param name="strings">The display catalog the name is read from.</param>
    /// <returns>The "Detected" label with the family's name in the display language.</returns>
    /// <exception cref="ArgumentNullException">The catalog is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The family has no name.</exception>
    /// <remarks>The value is resolved text: ask again when the display language changes.</remarks>
    internal static OverviewFact Detected(ArchiveSourceKind kind, IStringCatalog strings)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return new OverviewFact(Label("Detected"), strings.GetString(DetectedKey(kind)));
    }

    /// <summary>The archive family's name, as the source bar's Detected value shows it.</summary>
    internal static string DetectedName(ArchiveSourceKind kind, IStringCatalog strings) => strings.GetString(DetectedKey(kind));

    private static string DetectedKey(ArchiveSourceKind kind) => kind switch
    {
        ArchiveSourceKind.Omt => "Data.Overview.Detected.Omt",
        ArchiveSourceKind.InstallShield => "Data.Overview.Detected.InstallShield",
        ArchiveSourceKind.DiscImage => "Data.Overview.Detected.DiscImage",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The archive family has no display name.")
    };

    private static OverviewGroup Group(string key, params OverviewCount[] counts) => new(Label(key), counts);
    private static OverviewCount Count(string key, long count) => new(Label(key), count);
    private static DocumentText Label(string key) => DocumentText.Resource("Data.Overview." + key);
}
