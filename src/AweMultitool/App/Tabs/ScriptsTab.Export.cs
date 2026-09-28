using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.WinUI.Operations;
using Slfx77.Multitool.WinUI.Workflows;

namespace AweMultitool;

/// <summary>Exports captured parsed files and merged tables through shared owned jobs and portable staged writers.</summary>
public sealed partial class ScriptsTab
{
    private ExportJobPresenter<ScriptTableTsvRequest, bool>? _tsvExport;
    private bool _scriptExportBusy;
    private long _scriptExportRevision;

    /// <summary>Retains an explicitly chosen output folder without starting an export.</summary>
    /// <param name="sender">The shared destination input.</param><param name="e">The browse command.</param>
    private async void ExportDestination_BrowseRequested(object sender, RoutedEventArgs e)
    {
        if (_disposed || _workflowContext is not { IsClosing: false } context) return;
        await ObserveScriptCommandAsync(async () =>
        {
            await ExportDestination.PickAsync(() => context.Window.PickFolderAsync(),
                () => !_disposed && !context.IsClosing);
        });
    }

    /// <summary>Captures the selected file independently of the filtered object or dialogue-line selection.</summary>
    /// <param name="sender">The selected-file command.</param><param name="e">The native activation event.</param>
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing || _scriptExportBusy) return;
        await ObserveScriptCommandAsync(() => _selectedFile switch
        {
            ScriptFileRow file => ExportAsync([file.Entry], [], []),
            ScriptTableRow table => ExportAsync([], [table], []),
            Gen4TextFileRow text => ExportAsync([], [], [text]),
            _ => Task.CompletedTask
        });
    }

    /// <summary>Captures the complete file catalog, preserving levels-before-tables ordering regardless of visibility filters.</summary>
    /// <param name="sender">The all-files command.</param><param name="e">The native activation event.</param>
    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing || _scriptExportBusy) return;
        await ObserveScriptCommandAsync(() => ExportAsync(_catalog?.Levels.ToArray() ?? [],
            _files.OfType<ScriptTableRow>().ToArray(), _files.OfType<Gen4TextFileRow>().ToArray()));
    }

    /// <summary>Captures one original table for TSV without changing ordinary selected-file export.</summary>
    /// <param name="sender">The selected-table TSV command.</param><param name="e">The activation event.</param>
    private async void ExportSelectedTsv_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing || _scriptExportBusy || _selectedFile is not ScriptTableRow table) return;
        await ObserveScriptCommandAsync(() => ExportTsvAsync([table], Path.GetFileNameWithoutExtension(table.Path) + ".tsv"));
    }

    /// <summary>Captures all decoded tables without treating levels or Gen4 scripts as table rows.</summary>
    /// <param name="sender">The all-table TSV command.</param><param name="e">The activation event.</param>
    private async void ExportAllTsv_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing || _scriptExportBusy) return;
        await ObserveScriptCommandAsync(() => ExportTsvAsync(_files.OfType<ScriptTableRow>().ToArray(), "scripts.tsv"));
    }

    /// <summary>Retains the initiating source across destination picking and per-file publication, independent of preview changes.</summary>
    /// <param name="levels">Captured parsed levels in catalog order.</param>
    /// <param name="tables">Captured parsed tables in file-list order.</param>
    /// <param name="texts">Captured Gen4 definitions and scripts in original path order.</param>
    /// <returns>Completion after picking, publication and lease retirement.</returns>
    private async Task ExportAsync(GamScriptLevel[] levels, ScriptTableRow[] tables,
        Gen4TextFileRow[] texts)
    {
        if (levels.Length + tables.Length + texts.Length == 0) return;
        var revision = _scriptExportRevision;
        var status = Workflow.CaptureCurrentSourceStatus();
        _scriptExportBusy = true;
        RefreshScriptExportAvailability();
        try
        {
            await using var lease = _folder?.AcquireCurrent();
            if (lease is null || !CanExportScriptSource(lease.Snapshot, revision)) return;
            var snapshot = lease.Snapshot;
            status = WindowWorkflowContext.CaptureStatus(status, () => CanExportScriptSource(snapshot, revision));
            using var work = CancellationTokenSource.CreateLinkedTokenSource(snapshot.CancellationToken, _scriptsLifetime.Token);
            var root = _root;
            var asJson = ReferenceEquals(TableExportFormat.SelectedItem, TableJsonItem);
            var folder = await ExportDestination.CaptureAsync(() => Workflow.Window.PickFolderAsync(),
                () => CanExportScriptSource(snapshot, revision));
            if (folder is null || !CanExportScriptSource(snapshot, revision)) return;
            var export = _export ?? throw new InvalidOperationException("The script export presenter is not bound to a window.");
            var requests = levels.Select(entry => new ScriptExportRequest(entry.Level, folder, root, entry.Path))
                .Concat(tables.Select(table => new ScriptExportRequest(table.Table, folder, asJson,
                    root: root, sourcePath: table.Path)))
                .Concat(texts.Select(text => new ScriptExportRequest(text.Source, folder,
                    root: root, sourcePath: text.Source.Path)));
            var presentation = await export.RunAsync(
                new SequentialOperationRequest<ScriptExportRequest, OperationAttempt<bool>>(requests),
                RecoverableExportStatus.Create<ScriptExportRequest, bool>(static written => written, ExportInputName),
                cancellationToken: work.Token);
            presentation.ThrowIfUnreportedFailure();
            if (CanExportScriptSource(snapshot, revision) && presentation.Operation.Outcome == OperationJobOutcome.Completed &&
                presentation.Operation.Results.All(item => item.Result.IsSuccess && item.Result.Value))
                status.SetStatusResource("Scripts.ExportCatalogWritten", levels.Length, tables.Length, texts.Length, folder);
        }
        catch (OperationCanceledException) { /* Source retirement or explicit job cancellation preserves completed outputs. */ }
        catch (Exception error) { ReportScriptExportFailure(error, status, revision, ExportStatus); }
        finally
        {
            _scriptExportBusy = false;
            RefreshScriptExportAvailability();
        }
    }

    /// <summary>Streams captured table rows to atomic TSV output without constructing a merged string or byte buffer.</summary>
    /// <param name="tables">Original table references in the requested order.</param>
    /// <param name="suggestedName">A filename suggestion unrelated to later selection changes.</param>
    /// <returns>Completion after the native picker and shared write release their retained source lease.</returns>
    private async Task ExportTsvAsync(ScriptTableRow[] tables, string suggestedName)
    {
        if (tables.Length == 0 || !Workflow.Window.SupportsSaveFilePicker) return;
        var revision = _scriptExportRevision;
        var status = Workflow.CaptureCurrentSourceStatus();
        _scriptExportBusy = true;
        RefreshScriptExportAvailability();
        try
        {
            await using var lease = _folder?.AcquireCurrent();
            if (lease is null || !CanExportScriptSource(lease.Snapshot, revision)) return;
            var snapshot = lease.Snapshot;
            status = WindowWorkflowContext.CaptureStatus(status, () => CanExportScriptSource(snapshot, revision));
            using var work = CancellationTokenSource.CreateLinkedTokenSource(snapshot.CancellationToken, _scriptsLifetime.Token);
            var root = _root;
            var captured = tables.Select(table => (table.Table, root is null
                ? Path.GetFileName(table.Path) : Path.GetRelativePath(root, table.Path))).ToArray();
            var description = Workflow.Window.Localization.Language.Catalog.GetString("Scripts.Export.TsvFormat");
            var destination = await Workflow.Window.PickSaveFileAsync(suggestedName, description, [".tsv"], work.Token);
            if (destination is null || !CanExportScriptSource(snapshot, revision)) return;
            var export = _tsvExport ?? throw new InvalidOperationException("The table export presenter is not bound to a window.");
            var request = new ScriptTableTsvRequest(captured, destination);
            var presentation = await export.RunAsync(new SequentialOperationRequest<ScriptTableTsvRequest, bool>([request]),
                cancellationToken: work.Token);
            presentation.ThrowIfUnreportedFailure();
            if (CanExportScriptSource(snapshot, revision) && presentation.Operation.Results.Any(item => item.Result))
            {
                UiText.Bind(ExportStatus, TextBlock.TextProperty, "Scripts.Export.TsvWritten", tables.Length, destination);
                status.SetStatusResource("Scripts.Export.TsvWritten", tables.Length, destination);
            }
        }
        catch (OperationCanceledException) { /* The native picker or original source was canceled. */ }
        catch (Exception error) { ReportScriptExportFailure(error, status, revision, ExportStatus); }
        finally
        {
            _scriptExportBusy = false;
            RefreshScriptExportAvailability();
        }
    }

    /// <summary>Rejects obsolete source admission and results while allowing preview changes after capture.</summary>
    /// <param name="snapshot">The exact source retained before opening a picker.</param>
    /// <param name="revision">The original catalog lifetime.</param>
    /// <returns>Whether this source may still admit a job or publish its presentation.</returns>
    private bool CanExportScriptSource(BrowserSnapshot snapshot, long revision) => !_disposed && !Workflow.IsClosing &&
        revision == _scriptExportRevision && ReferenceEquals(snapshot, _dialogueRowsSnapshot) &&
        !snapshot.CancellationToken.IsCancellationRequested && _folder?.IsCurrent(snapshot) == true;

    /// <summary>Serializes writes that share a status area while leaving browsing and preview selection available.</summary>
    private void RefreshScriptExportAvailability()
    {
        if (!_constructed || _disposed || _workflowContext is null) return;
        var available = !_scriptExportBusy && _dialogueRowsSnapshot is { } snapshot &&
            CanExportScriptSource(snapshot, _scriptExportRevision);
        ExportSelectedButton.IsEnabled = available && _selectedFile is not null;
        ExportAllButton.IsEnabled = available && _files.Count > 0;
        TableExportFormat.IsEnabled = !_scriptExportBusy;
        ExportSelectedTsvButton.IsEnabled = available && Workflow.Window.SupportsSaveFilePicker && _selectedFile is ScriptTableRow;
        ExportAllTsvButton.IsEnabled = available && Workflow.Window.SupportsSaveFilePicker && _files.OfType<ScriptTableRow>().Any();
    }

    /// <summary>Revokes obsolete output presentation without releasing active source leases early.</summary>
    private void RetireScriptExports()
    {
        ++_scriptExportRevision;
        _export?.Cancel();
        _tsvExport?.Cancel();
        _voiceExport?.Cancel();
        _export?.ClearPresentation();
        _tsvExport?.ClearPresentation();
        _voiceExport?.ClearPresentation();
    }

    /// <summary>Publishes a pending marker before a native picker can reenter teardown, then observes command failures.</summary>
    /// <param name="command">A source-owning picker and job workflow whose inputs are captured synchronously.</param>
    /// <returns>Completion after its already-published shutdown marker is retired.</returns>
    private async Task ObserveScriptCommandAsync(Func<Task> command)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TrackDialogue(completion.Task);
        try { await command(); }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceWarning("Script export ownership failed: {0}", error);
            if (!_disposed && !Workflow.IsClosing) Workflow.Window.ReportFailure(nameof(ScriptsTab), error);
        }
        finally { completion.TrySetResult(); }
    }

    /// <summary>Reports an original-source failure without restoring a retired status panel.</summary>
    /// <param name="error">The observed picker, processing or ownership error.</param>
    /// <param name="status">Status authority captured for the initiating source.</param>
    /// <param name="revision">The catalog lifetime that requested the operation.</param>
    /// <param name="target">The retained script or dialogue export status field.</param>
    private void ReportScriptExportFailure(Exception error, IWindowWorkflowServices status, long revision, TextBlock target)
    {
        System.Diagnostics.Trace.TraceWarning("Script export failed: {0}", error);
        if (_dialogueRowsSnapshot is not { } snapshot || !CanExportScriptSource(snapshot, revision)) return;
        UiText.Bind(target, TextBlock.TextProperty, "Scripts.Export.Failed", error.Message);
        status.ReportFailure(nameof(ScriptsTab), error);
    }

    /// <summary>Starts every export owner's retirement before awaiting any failure.</summary>
    /// <returns>Completion after file, TSV and voice jobs have all drained.</returns>
    private async Task DisposeScriptExportsAsync()
    {
        List<Task> pending = [];
        try { if (_export is not null) pending.Add(_export.DisposeAsync().AsTask()); }
        catch (Exception error) { pending.Add(Task.FromException(error)); }
        try { if (_tsvExport is not null) pending.Add(_tsvExport.DisposeAsync().AsTask()); }
        catch (Exception error) { pending.Add(Task.FromException(error)); }
        try { if (_voiceExport is not null) pending.Add(_voiceExport.DisposeAsync().AsTask()); }
        catch (Exception error) { pending.Add(Task.FromException(error)); }
        await Task.WhenAll(pending);
    }

    /// <summary>Identifies failed inputs by captured source paths rather than the current selection.</summary>
    /// <param name="request">The original job request.</param><returns>The relative path, filename or output path.</returns>
    private static string ExportInputName(ScriptExportRequest request)
    {
        if (request.SourcePath is null) return request.OutputPath;
        return request.Root is null ? Path.GetFileName(request.SourcePath) : Path.GetRelativePath(request.Root, request.SourcePath);
    }

    /// <summary>Cancels the file or merged-table job while preserving already-published outputs.</summary>
    /// <param name="sender">The cancel command.</param><param name="e">The activation event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs e)
    {
        _export?.Cancel();
        _tsvExport?.Cancel();
    }
}
