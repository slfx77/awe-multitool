using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Script;
using Slfx77.Multitool.Core.Documents;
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

    private static OverviewGroup Group(string key, params OverviewCount[] counts) => new(Label(key), counts);
    private static OverviewCount Count(string key, long count) => new(Label(key), count);
    private static DocumentText Label(string key) => DocumentText.Resource("Data.Overview." + key);
}
