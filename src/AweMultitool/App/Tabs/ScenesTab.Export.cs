using Slfx77.Multitool.WinUI.Operations;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool;

/// <summary>Admits selected and complete-catalog scene exports through one shared native job presenter.</summary>
public sealed partial class ScenesTab
{
    private bool _pickingExportFolder;

    /// <summary>Captures one source generation, scene, format and layers before resolving the typed or picked destination.</summary>
    /// <param name="sender">The existing selected-scene command.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing || _mapSource is not { } snapshot ||
            !Workflow.Workspace.Session.IsCurrent(snapshot)) return;
        var revision = _catalogRevision;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureSourceStatus(snapshot),
            () => !_disposed && revision == _catalogRevision);
        try
        {
            if (_selectedBrowserItem is not { } selected || _root is not { } root) return;
            var options = SceneComposition.Snapshot(CurrentLayerOptions());
            var format = CurrentExportFormat();
            var current = _current;
            var folder = await CaptureExportFolderAsync();
            if (folder is null || !CanExportSource(snapshot, revision)) return;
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
        }
        catch (Exception exception)
        {
            if (!_disposed && !Workflow.IsClosing) status.ReportFailure(nameof(ScenesTab), exception);
        }
    }

    /// <summary>Captures the complete catalog and format while retaining PNG-specific batch skip rules.</summary>
    /// <param name="sender">The existing all-scenes command.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing || _mapSource is not { } snapshot ||
            !Workflow.Workspace.Session.IsCurrent(snapshot)) return;
        var revision = _catalogRevision;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureSourceStatus(snapshot),
            () => !_disposed && revision == _catalogRevision);
        try
        {
            var entries = _browserItems;
            if (entries.Length == 0 || _root is not { } root) return;
            var format = CurrentExportFormat();
            var folder = await CaptureExportFolderAsync();
            if (folder is null || !CanExportSource(snapshot, revision)) return;
            var requests = entries.Select(item => item.Scene is { } entry
                ? new SceneBrowserExportRequest(new SceneExportRequest(entry, root, folder,
                    new SceneCompositorOptions(), requireDrawableArt: true,
                    useRelativeLayout: true, format: format))
                : new SceneBrowserExportRequest(item.Chapter!, root, folder));
            await RunExportAsync(requests, batch: true, snapshot, revision);
        }
        catch (Exception exception)
        {
            if (!_disposed && !Workflow.IsClosing) status.ReportFailure(nameof(ScenesTab), exception);
        }
    }

    /// <summary>Uses the explicitly entered destination or retains the existing picker when the field is empty.</summary>
    /// <returns>A validated absolute path, or null for invalid input, dismissal or workflow retirement.</returns>
    /// <remarks>The caller captures its source and options before awaiting and checks their generation afterward.
    /// This method neither starts an export nor creates the destination directory.</remarks>
    private async Task<string?> CaptureExportFolderAsync()
    {
        if (!ExportDestination.TryCapturePath(out var path)) return null;
        return path ?? await PickExportFolderAsync();
    }

    /// <summary>Lets the user fill the same editable field through the window's optional stock folder picker.</summary>
    /// <param name="sender">The shared destination control's Browse button.</param>
    /// <param name="e">The native button activation.</param>
    private async void BrowseExportDestination_Click(object sender, RoutedEventArgs e)
    {
        try { await PickExportFolderAsync(); }
        catch (Exception exception)
        {
            if (!_disposed && !Workflow.IsClosing) Workflow.Window.ReportFailure(nameof(ScenesTab), exception);
        }
    }

    /// <summary>Serializes optional picking and retains the accepted path for this pane's lifetime.</summary>
    /// <returns>The selected path, or null when already picking, dismissed or retired.</returns>
    /// <remarks>Editing is disabled only while picking. Navigation and language changes retain the field;
    /// no global setting is written and no output directory is created.</remarks>
    private async Task<string?> PickExportFolderAsync()
    {
        if (_disposed || Workflow.IsClosing || _pickingExportFolder) return null;
        _pickingExportFolder = true;
        ExportDestination.IsEnabled = false;
        try
        {
            var folder = await Workflow.Window.PickFolderAsync();
            if (_disposed || Workflow.IsClosing || folder is null) return null;
            ExportDestination.Path = folder;
            return folder;
        }
        finally
        {
            _pickingExportFolder = false;
            if (!_disposed) ExportDestination.IsEnabled = true;
        }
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
    /// <returns>Whether a write was confirmed, after processing and owned-input retirement; closure suppresses further reporting.</returns>
    private async Task<bool> RunExportAsync(IEnumerable<SceneBrowserExportRequest> requests, bool batch,
        BrowserSnapshot snapshot, long revision)
    {
        if (!CanExportSource(snapshot, revision)) return false;
        var export = _export ?? throw new InvalidOperationException("The scene export presenter is not bound to a window.");
        BrowserLease? inputOwner = snapshot.AcquireLease();
        try
        {
            var execution = export.RunAsync(new SequentialOperationRequest<SceneBrowserExportRequest, OperationAttempt<bool>>(requests),
                RecoverableExportStatus.Create<SceneBrowserExportRequest, bool>(static written => written,
                    static request => Path.GetRelativePath(request.Root, request.SourcePath)),
                inputOwner: inputOwner, cancellationToken: snapshot.CancellationToken);
            inputOwner = null;
            _ = Track(execution);
            var presentation = await execution;
            if (_disposed || Workflow.IsClosing) return false;
            if (batch)
                presentation.ThrowIfUnreportedFailure(error => error is
                    InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException);
            else
                presentation.ThrowIfUnreportedFailure();
            return presentation.Operation.Results.Any(item => item.Result.IsSuccess && item.Result.Value);
        }
        finally
        {
            if (inputOwner is not null) await inputOwner.DisposeAsync();
        }
    }

    /// <summary>Rejects destination resolution or export admission after source replacement, catalog reload or window retirement.</summary>
    /// <param name="snapshot">The initiating catalog's source identity, never recaptured from the current workspace.</param>
    /// <param name="revision">The initiating catalog revision, independent of selection and layer changes.</param>
    /// <returns>Whether that catalog and its borrowed paths are still eligible for a new export.</returns>
    private bool CanExportSource(BrowserSnapshot snapshot, long revision) =>
        !_disposed && !Workflow.IsClosing && revision == _catalogRevision &&
        ReferenceEquals(_mapSource, snapshot) && Workflow.Workspace.Session.IsCurrent(snapshot);

    /// <summary>Requests cancellation while the shared owner retains any admitted write until it completes.</summary>
    /// <param name="sender">The existing cancel command.</param>
    /// <param name="e">The native activation event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export?.Cancel();
}
