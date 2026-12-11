using System.Globalization;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Presentation.Dialogue;
using Slfx77.Multitool.Core.Presentation.Reports;

namespace AweMultitool.Core.Presentation.Reports;

internal sealed record AweFileReport(ReportEntry Entry, string RelativeOutput, ScriptTable? JsonTable = null,
    GamLevel? JsonLevel = null);

/// <summary>Plans read-only previews over the parsed AWE folder catalog without retaining a second copy of its text.</summary>
internal static class AweReportCatalog
{
    internal static IReadOnlyList<AweFileReport> Build(string root, ScriptBrowserCatalogResult catalog)
    {
        var reports = new List<AweFileReport>();
        foreach (var source in catalog.Tables.Concat(catalog.PlainTextDialogue))
        {
            var relative = Path.GetRelativePath(root, source.Path);
            var kind = IsDialogue(source) ? "Dialogue table" : "Script table";
            var extension = Path.GetExtension(relative).Equals(".txt", StringComparison.OrdinalIgnoreCase)
                ? ".report.txt" : ".txt";
            reports.Add(ForSource(relative, extension, kind, (writer, token) => WriteTable(source.Table, writer, token), source.Table));
        }

        foreach (var source in catalog.TextFiles)
        {
            var relative = Path.GetRelativePath(root, source.Path);
            reports.Add(source.Definition is not null
                ? ForSource(relative, ".def.txt", "Definition", (writer, token) => WriteGen4(source, writer, token))
                : ForSource(relative, ".script.txt", "Script", (writer, token) => WriteGen4(source, writer, token)));
        }

        var linkCounts = catalog.Catalog.Links.GroupBy(static link => link.SourceLevel)
            .ToDictionary(static group => group.Key, static group => group.Count());
        foreach (var source in catalog.Catalog.Levels)
        {
            var relative = Path.GetRelativePath(root, source.Path);
            var links = linkCounts.GetValueOrDefault(source);
            reports.Add(ForSource(relative, ".gam.txt", "Level summary",
                (writer, token) => WriteLevel(source, links, writer, token), level: source.Level));
        }

        if (catalog.Tables.Count > 0)
            reports.Add(MergedTables("scripts.tsv", root, catalog.Tables));
        var dialogue = catalog.Tables.Concat(catalog.PlainTextDialogue).Where(IsDialogue).ToArray();
        if (dialogue.Length > 0)
            reports.Add(MergedTables("dialogue.tsv", root, dialogue));

        return reports;
    }

    private static bool IsDialogue(ScriptTableSource source) =>
        source.Table.Kind == ScriptTableKind.Dialogue || AweDialogueCatalog.HasAuthoredLines(source);

    private static AweFileReport ForSource(string relative, string extension, string kind,
        Action<TextWriter, CancellationToken> write, ScriptTable? table = null, GamLevel? level = null)
    {
        var output = Path.ChangeExtension(relative, extension);
        return new AweFileReport(new ReportEntry(relative, Path.GetFileName(output), kind, write), output, table, level);
    }

    private static AweFileReport MergedTables(string file, string root, IReadOnlyList<ScriptTableSource> tables)
    {
        var inputs = tables.Select(source => (source.Table, Path.GetRelativePath(root, source.Path))).ToArray();
        return new AweFileReport(new ReportEntry($"merged:{file}", file, "TSV",
            (writer, token) =>
            {
                writer.Write(ScriptTableExport.TsvHeader);
                foreach (var (table, relative) in inputs)
                {
                    token.ThrowIfCancellationRequested();
                    ScriptTableExport.WriteTsvRowsAsync(table, relative, writer, token).GetAwaiter().GetResult();
                }
            }), file);
    }

    private static void WriteTable(ScriptTable table, TextWriter writer, CancellationToken token)
    {
        for (var index = 0; index < table.Lines.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            if (index != 0) writer.Write('\n');
            writer.Write(table.Lines[index].Text);
        }
    }

    private static void WriteGen4(Gen4TextSource source, TextWriter writer, CancellationToken token)
    {
        if (source.Definition is { } definition)
        {
            foreach (var (key, value) in definition.Resolved)
            {
                token.ThrowIfCancellationRequested();
                writer.Write(key);
                writer.Write('=');
                writer.Write(value);
                writer.Write('\n');
            }
        }
        else if (source.Script is { } script)
        {
            foreach (var line in script.Lines)
            {
                token.ThrowIfCancellationRequested();
                writer.Write(line.Raw);
                writer.Write('\n');
            }
        }
    }

    private static void WriteLevel(GamScriptLevel level, int links, TextWriter writer, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        writer.Write(string.Create(CultureInfo.InvariantCulture,
            $"{level.FileName}\nLevel ID\t{level.Level.LevelId}\nObjects\t{level.Level.Objects.Count}\nLinks\t{links}\n"));
    }
}
