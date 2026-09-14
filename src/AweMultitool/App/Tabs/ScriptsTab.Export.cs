using AweMultitool.Core.Formats.Level;
using Microsoft.UI.Xaml;

namespace AweMultitool;

/// <summary>
///     The export pane. Levels are written through <see cref="GamJsonWriter" />, so the tree matches what
///     the <c>gam --json</c> verb produces; tables are written as the decoded plain text.
/// </summary>
public sealed partial class ScriptsTab
{
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            switch (FileList.SelectedItem)
            {
                case ScriptFileRow file:
                    await ExportAsync([file.Entry], []);
                    break;
                case ScriptTableRow table:
                    await ExportAsync([], [table]);
                    break;
                default:
                    return;
            }
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(ScriptsTab), ex);
        }
    }

    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var levels = _catalog?.Levels ?? [];
            var tables = _files.OfType<ScriptTableRow>().ToList();
            await ExportAsync(levels, tables);
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(ScriptsTab), ex);
        }
    }

    private async Task ExportAsync(IReadOnlyList<GamScriptLevel> levels, List<ScriptTableRow> tables)
    {
        if (levels.Count == 0 && tables.Count == 0)
        {
            return;
        }

        // The selected objects/tables are already parsed; preserve their root across the output picker.
        var root = _root;
        var folder = await Workflow.Window.PickFolderAsync();
        if (folder is null || _disposed || Workflow.IsClosing)
        {
            return;
        }

        await Task.Run(() =>
        {
            foreach (var entry in levels)
            {
                // The source tree's shape is kept: level file names repeat between installs, and a
                // flat export would overwrite one game's Level1 with the other's while reporting
                // both written.
                GamJsonWriter.WriteTo(
                    entry.Level,
                    Path.Combine(folder, Path.ChangeExtension(ExportRelative(root, entry.Path), ".json")));
            }

            foreach (var table in tables)
            {
                WriteTable(table, root, folder);
            }
        }, CancellationToken.None); // Export owns captured data independently of the browsing source.

        ExportStatus.Text = $"Wrote {levels.Count} level(s) and {tables.Count} table(s) to {folder}.";
        Workflow.Window.SetStatus(ExportStatus.Text);
    }

    /// <summary>
    ///     Writes one table under the chosen folder, keeping the install's directory shape: table names
    ///     repeat between a game's subfolders, so flattening them would overwrite silently.
    /// </summary>
    private static void WriteTable(ScriptTableRow table, string? root, string folder)
    {
        var target = Path.Combine(folder, Path.ChangeExtension(ExportRelative(root, table.Path), ".txt"));

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, table.Table.ToText());
    }

    /// <summary>
    ///     The source's path relative to the scanned root, refusing to leave the export folder: a root
    ///     that no longer contains the source (a reload raced the scan, another drive) yields a rooted
    ///     or <c>..</c> path, and combining that would write into the game install instead.
    /// </summary>
    private static string ExportRelative(string? root, string sourcePath)
    {
        var relative = root is null ? Path.GetFileName(sourcePath) : Path.GetRelativePath(root, sourcePath);

        return Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal)
            ? Path.GetFileName(sourcePath)
            : relative;
    }
}
