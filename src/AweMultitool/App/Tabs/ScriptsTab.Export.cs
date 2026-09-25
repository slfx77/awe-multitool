using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.WinUI.Operations;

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
            switch (_selectedFile)
            {
                case ScriptFileRow file:
                    await ExportAsync([file.Entry], [], []);
                    break;
                case ScriptTableRow table:
                    await ExportAsync([], [table], []);
                    break;
                case Gen4TextFileRow text:
                    await ExportAsync([], [], [text]);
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
        try { await ExportAsync(_catalog?.Levels ?? [], _files.OfType<ScriptTableRow>().ToList(),
            _files.OfType<Gen4TextFileRow>().ToList()); }
        catch (Exception exception)
        {
            if (!_disposed && !Workflow.IsClosing) status.ReportFailure(nameof(ScriptsTab), exception);
        }
    }

    /// <summary>Queues parsed exports independently of source replacement and observes every completed write and failure.</summary>
    /// <param name="levels">The captured parsed levels in existing catalog order.</param>
    /// <param name="tables">The captured parsed tables in existing file-list order.</param>
    /// <param name="texts">Captured Gen4 definitions and scripts in original path order, independent of filters.</param>
    /// <returns>Completion after output selection, processing and shared job retirement.</returns>
    private async Task ExportAsync(IReadOnlyList<GamScriptLevel> levels, List<ScriptTableRow> tables,
        List<Gen4TextFileRow> texts)
    {
        if (levels.Count == 0 && tables.Count == 0 && texts.Count == 0) return;
        var status = Workflow.CaptureCurrentSourceStatus();
        var root = _root;
        var folder = await Workflow.Window.PickFolderAsync();
        if (folder is null || _disposed || Workflow.IsClosing) return;
        var export = _export ?? throw new InvalidOperationException("The script export presenter is not bound to a window.");
        var requests = levels.Select(entry => new ScriptExportRequest(entry.Level, folder, root, entry.Path))
            .Concat(tables.Select(table => new ScriptExportRequest(table.Table, folder,
                root: root, sourcePath: table.Path)))
            .Concat(texts.Select(text => new ScriptExportRequest(text.Source, folder,
                root: root, sourcePath: text.Source.Path)));
        var execution = export.RunAsync(new SequentialOperationRequest<ScriptExportRequest, OperationAttempt<bool>>(requests),
            RecoverableExportStatus.Create<ScriptExportRequest, bool>(static written => written, ExportInputName),
            cancellationToken: CancellationToken.None);
        TrackDialogue(execution);
        var presentation = await execution;
        if (_disposed || Workflow.IsClosing) return;
        presentation.ThrowIfUnreportedFailure();
        if (presentation.Operation.Outcome == OperationJobOutcome.Completed &&
            presentation.Operation.Results.All(item => item.Result.IsSuccess && item.Result.Value))
            status.SetStatusResource("Scripts.ExportCatalogWritten", levels.Count, tables.Count, texts.Count, folder);
    }

    /// <summary>Identifies failed inputs from their captured source paths rather than current selection or display text.</summary>
    /// <param name="request">The original job request, retained after source replacement.</param>
    /// <returns>The source-relative path when available, otherwise its filename or exact output path.</returns>
    private static string ExportInputName(ScriptExportRequest request)
    {
        if (request.SourcePath is null) return request.OutputPath;
        return request.Root is null ? Path.GetFileName(request.SourcePath) : Path.GetRelativePath(request.Root, request.SourcePath);
    }

    /// <summary>Cancels pending items while retaining any admitted write until its original result is recorded.</summary>
    /// <param name="sender">The native cancel command.</param>
    /// <param name="e">The activation event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export?.Cancel();
}
