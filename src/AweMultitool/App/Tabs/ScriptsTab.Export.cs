using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool;

/// <summary>Exports captured parsed levels and tables through the same portable writers as the CLI.</summary>
public sealed partial class ScriptsTab
{
    /// <summary>Exports the selected file, independently of the filtered object or dialogue-line selection.</summary>
    /// <param name="sender">The existing selected-file command.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing) return;
        var status = Workflow.CaptureCurrentSourceStatus();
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
            }
        }
        catch (Exception exception)
        {
            if (!_disposed && !Workflow.IsClosing) status.ReportFailure(nameof(ScriptsTab), exception);
        }
    }

    /// <summary>Exports the complete captured file catalog, preserving levels-before-tables ordering.</summary>
    /// <param name="sender">The existing all-files command.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing) return;
        var status = Workflow.CaptureCurrentSourceStatus();
        try { await ExportAsync(_catalog?.Levels ?? [], _files.OfType<ScriptTableRow>().ToList()); }
        catch (Exception exception)
        {
            if (!_disposed && !Workflow.IsClosing) status.ReportFailure(nameof(ScriptsTab), exception);
        }
    }

    /// <summary>Queues parsed exports independently of source replacement and observes every completed write and failure.</summary>
    /// <param name="levels">The captured parsed levels in existing catalog order.</param>
    /// <param name="tables">The captured parsed tables in existing file-list order.</param>
    /// <returns>Completion after output selection, processing and shared job retirement.</returns>
    private async Task ExportAsync(IReadOnlyList<GamScriptLevel> levels, List<ScriptTableRow> tables)
    {
        if (levels.Count == 0 && tables.Count == 0) return;
        var status = Workflow.CaptureCurrentSourceStatus();
        var root = _root;
        var folder = await Workflow.Window.PickFolderAsync();
        if (folder is null || _disposed || Workflow.IsClosing) return;
        var export = _export ?? throw new InvalidOperationException("The script export presenter is not bound to a window.");
        var requests = levels.Select(entry => new ScriptExportRequest(entry.Level, folder, root, entry.Path))
            .Concat(tables.Select(table => new ScriptExportRequest(table.Table, folder,
                root: root, sourcePath: table.Path)));
        var execution = export.RunAsync(new SequentialOperationRequest<ScriptExportRequest, bool>(requests),
            cancellationToken: CancellationToken.None);
        TrackDialogue(execution);
        var presentation = await execution;
        if (_disposed || Workflow.IsClosing) return;
        // The original selected/all writer stopped and reported every failure, without per-item skip rules.
        presentation.ThrowIfUnreportedFailure();
        if (presentation.Operation.Outcome == OperationJobOutcome.Completed)
            status.SetStatus($"Wrote {levels.Count} level(s) and {tables.Count} table(s) to {folder}.");
    }

    /// <summary>Cancels pending items while retaining any admitted write until its original result is recorded.</summary>
    /// <param name="sender">The native cancel command.</param>
    /// <param name="e">The activation event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export?.Cancel();
}
