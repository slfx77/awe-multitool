using Slfx77.Multitool.WinUI.Operations;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.WinUI.Workflows;

namespace AweMultitool;

/// <summary>Owns complete selected and catalog export commands around the shared native job presenter.</summary>
public sealed partial class ScenesTab
{
    /// <summary>Captures one source generation, scene, format and layers before resolving the typed or picked destination.</summary>
    /// <param name="sender">The existing selected-scene command.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_exportActions.IsBusy || _mapSource is not { } snapshot ||
            !CanExportSource(snapshot, _catalogRevision)) return;
        var revision = _catalogRevision;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureSourceStatus(snapshot),
            () => CanExportSource(snapshot, revision));
        try
        {
            if (_selectedBrowserItem is not { } selected || _root is not { } root) return;
            var options = SceneComposition.Snapshot(CurrentLayerOptions());
            var format = CurrentExportFormat();
            var current = _current;
            await _exportActions.RunAsync(() => ExportAsync(snapshot, revision, status, async folder =>
            {
                var request = selected.Scene is { } entry
                    ? new SceneBrowserExportRequest(new SceneExportRequest(entry, root, folder, options, current,
                        useRelativeLayout: true, format: format))
                    : new SceneBrowserExportRequest(selected.Chapter!, root, folder);
                if (await RunExportAsync([request], batch: false, snapshot, revision) && CanExportSource(snapshot, revision))
                {
                    if (format == SceneExportFormat.Grids && selected.Scene is not null)
                        status.SetStatusResource("Scene.ExportGridsWritten", Path.GetFileName(request.SourcePath));
                    else
                        status.SetStatusResource("Scene.ExportWritten", Path.GetFileName(request.Destination));
                }
            }));
        }
        catch (Exception exception)
        {
            if (!_disposed && !Workflow.IsClosing) status.ReportFailure(nameof(ScenesTab), exception);
        }
    }

    /// <summary>Captures the complete catalog, format and depth order before destination picking.</summary>
    /// <remarks>Every batch scene includes all of its layers and background; selected-scene visibility does not carry across scenes.</remarks>
    /// <param name="sender">The existing all-scenes command.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        if (_exportActions.IsBusy || _mapSource is not { } snapshot ||
            !CanExportSource(snapshot, _catalogRevision)) return;
        var revision = _catalogRevision;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureSourceStatus(snapshot),
            () => CanExportSource(snapshot, revision));
        try
        {
            var entries = _browserItems;
            if (entries.Length == 0 || _root is not { } root) return;
            var format = CurrentExportFormat();
            var depthOrder = CurrentDepthOrder();
            await _exportActions.RunAsync(() => ExportAsync(snapshot, revision, status, async folder =>
            {
                var requests = entries.Select(item => item.Scene is { } entry
                    ? new SceneBrowserExportRequest(new SceneExportRequest(entry, root, folder,
                        new SceneCompositorOptions { DepthOrder = depthOrder }, requireDrawableArt: true,
                        useRelativeLayout: true, format: format))
                    : new SceneBrowserExportRequest(item.Chapter!, root, folder));
                await RunExportAsync(requests, batch: true, snapshot, revision);
            }));
        }
        catch (Exception exception)
        {
            if (!_disposed && !Workflow.IsClosing) status.ReportFailure(nameof(ScenesTab), exception);
        }
    }

    /// <summary>Retains the original source before destination picking and through processing, presentation and cleanup.</summary>
    /// <param name="snapshot">The source captured before shared admission can reenter native controls.</param>
    /// <param name="revision">The original catalog revision, independent of later selection and layer changes.</param>
    /// <param name="status">The initiating source's retained status authority.</param>
    /// <param name="export">Publishes the captured scene or complete catalog to the admitted destination.</param>
    /// <returns>Completion after the picker, job callbacks and source-lease retirement settle.</returns>
    private async Task ExportAsync(BrowserSnapshot snapshot, long revision, IWindowWorkflowServices status,
        Func<string, Task> export)
    {
        if (!CanExportSource(snapshot, revision)) return;
        try
        {
            await using var lease = snapshot.AcquireLease();
            var folder = await ExportDestination.CaptureAsync(Workflow.Window.PickFolderAsync,
                () => CanExportSource(snapshot, revision));
            if (folder is null || !CanExportSource(snapshot, revision)) return;
            await export(folder);
        }
        catch (OperationCanceledException) { /* Source retirement or job cancellation preserves completed outputs. */ }
        catch (Exception exception) when (!_disposed)
        {
            status.ReportFailure(nameof(ScenesTab), exception);
        }
    }

    /// <summary>Lets the user fill the same editable field through the window's optional stock folder picker.</summary>
    /// <param name="sender">The shared destination control's Browse button.</param>
    /// <param name="e">The native button activation.</param>
    private async void BrowseExportDestination_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || _workflowContext is not { IsClosing: false } context) return;
        await _destinationActions.RunAsync(async () =>
        {
            await ExportDestination.PickAsync(context.Window.PickFolderAsync, () => !_disposed && !context.IsClosing);
        });
    }

    /// <summary>Reads stable item identities without interpreting localized labels or retaining the native picker.</summary>
    /// <returns>The selected representation, defaulting to the established PNG workflow.</returns>
    private SceneExportFormat CurrentExportFormat() => (ExportFormat.SelectedItem as ComboBoxItem)?.Tag switch
    {
        "Text" => SceneExportFormat.Text,
        "Json" => SceneExportFormat.Json,
        "Grids" => SceneExportFormat.Grids,
        _ => SceneExportFormat.Png
    };

    /// <summary>Serializes every scene export and observes processing, cancellation, cleanup and native display failures.</summary>
    /// <param name="requests">The captured ordered plan, independent of later layer or selection changes.</param>
    /// <param name="batch">Retains the legacy batch runner's expected execution failures in its local export status.</param>
    /// <param name="snapshot">The exact source captured before resolving the destination, retained through the last admitted write.</param>
    /// <param name="revision">The catalog revision that supplied the entries and companion-resolution root.</param>
    /// <returns>Whether a write was confirmed while the captured source remains current; the command retains its lease through result handling.</returns>
    private async Task<bool> RunExportAsync(IEnumerable<SceneBrowserExportRequest> requests, bool batch,
        BrowserSnapshot snapshot, long revision)
    {
        if (!CanExportSource(snapshot, revision)) return false;
        var export = _export ?? throw new InvalidOperationException("The scene export presenter is not bound to a window.");
        var presentation = await export.RunAsync(
            new SequentialOperationRequest<SceneBrowserExportRequest, OperationAttempt<bool>>(requests),
            RecoverableExportStatus.Create<SceneBrowserExportRequest, bool>(static written => written,
                static request => Path.GetRelativePath(request.Root, request.SourcePath)),
            cancellationToken: snapshot.CancellationToken);
        if (batch)
            presentation.ThrowIfUnreportedFailure(error => error is
                InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException);
        else
            presentation.ThrowIfUnreportedFailure();
        return CanExportSource(snapshot, revision) &&
            presentation.Operation.Results.Any(item => item.Result.IsSuccess && item.Result.Value);
    }

    /// <summary>Keeps selected and complete-catalog export admission exclusive throughout picker and job callbacks.</summary>
    private void RefreshExportAvailability()
    {
        if (!_constructed || _disposed || _workflowContext is null) return;
        var available = !_exportActions.IsBusy && _mapSource is { } snapshot &&
            CanExportSource(snapshot, _catalogRevision);
        ExportSelectedButton.IsEnabled = available && _selectedBrowserItem is not null;
        ExportAllButton.IsEnabled = available && _browserItems.Length > 0;
    }

    /// <summary>Reports live owner callbacks and independent destination-picker errors without recapturing source authority.</summary>
    /// <param name="error">The original workflow or presentation failure; shutdown failures remain with the owner.</param>
    private void ReportExportCommandFailure(Exception error)
    {
        if (!_disposed && _workflowContext is { IsClosing: false } context)
            context.Window.ReportFailure(nameof(ScenesTab), error);
    }

    /// <summary>Rejects destination resolution or export admission after source replacement, catalog reload or window retirement.</summary>
    /// <param name="snapshot">The initiating catalog's source identity, never recaptured from the current workspace.</param>
    /// <param name="revision">The initiating catalog revision, independent of selection and layer changes.</param>
    /// <returns>Whether that catalog and its borrowed paths are still eligible for a new export.</returns>
    private bool CanExportSource(BrowserSnapshot snapshot, long revision) =>
        !_disposed && !Workflow.IsClosing && revision == _catalogRevision &&
        ReferenceEquals(_mapSource, snapshot) && !snapshot.CancellationToken.IsCancellationRequested &&
        Workflow.Workspace.Session.IsCurrent(snapshot);

    /// <summary>Requests cancellation while the shared owner retains any admitted write until it completes.</summary>
    /// <param name="sender">The existing cancel command.</param>
    /// <param name="e">The native activation event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export?.Cancel();
}
