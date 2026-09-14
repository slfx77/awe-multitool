using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool;

/// <summary>Admits selected and complete-catalog scene exports through one shared native job presenter.</summary>
public sealed partial class ScenesTab
{
    /// <summary>Captures one scene and its layer choices before opening the destination picker.</summary>
    /// <param name="sender">The existing selected-scene command.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing) return;
        var revision = _catalogRevision;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureCurrentSourceStatus(),
            () => !_disposed && revision == _catalogRevision);
        try
        {
            if (_selected is not { } entry || _root is not { } root) return;
            var options = SceneComposition.Snapshot(CurrentLayerOptions());
            var current = _current;
            var folder = await Workflow.Window.PickFolderAsync();
            if (folder is null || _disposed || Workflow.IsClosing || revision != _catalogRevision) return;
            var request = new SceneExportRequest(entry, root, folder, options, current, useRelativeLayout: true);
            if (await RunExportAsync([request], batch: false) && !_disposed && !Workflow.IsClosing &&
                revision == _catalogRevision)
            {
                var path = SceneExportOperation.GuiDestination(root, folder, entry);
                status.SetStatus($"Wrote {Path.GetFileName(path)}.");
            }
        }
        catch (Exception exception)
        {
            if (!_disposed && !Workflow.IsClosing) status.ReportFailure(nameof(ScenesTab), exception);
        }
    }

    /// <summary>Captures the complete catalog and retains its existing full-scene batch skip rules.</summary>
    /// <param name="sender">The existing all-scenes command.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing) return;
        var revision = _catalogRevision;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureCurrentSourceStatus(),
            () => !_disposed && revision == _catalogRevision);
        try
        {
            var entries = _entries;
            if (entries.Count == 0 || _root is not { } root) return;
            var folder = await Workflow.Window.PickFolderAsync();
            if (folder is null || _disposed || Workflow.IsClosing || revision != _catalogRevision) return;
            var requests = entries.Select(entry => new SceneExportRequest(entry, root, folder,
                new SceneCompositorOptions(), requireDrawableArt: true, skipExpectedFailures: true, useRelativeLayout: true));
            await RunExportAsync(requests, batch: true);
        }
        catch (Exception exception)
        {
            if (!_disposed && !Workflow.IsClosing) status.ReportFailure(nameof(ScenesTab), exception);
        }
    }

    /// <summary>Serializes every scene export and observes processing, cancellation, cleanup and native display failures.</summary>
    /// <param name="requests">The captured ordered plan, independent of later layer or selection changes.</param>
    /// <param name="batch">Retains the legacy batch runner's expected execution failures in its local export status.</param>
    /// <returns>Whether a write was confirmed, after processing and owned-input retirement; closure suppresses further reporting.</returns>
    private async Task<bool> RunExportAsync(IEnumerable<SceneExportRequest> requests, bool batch)
    {
        var export = _export ?? throw new InvalidOperationException("The scene export presenter is not bound to a window.");
        var execution = export.RunAsync(new SequentialOperationRequest<SceneExportRequest, bool>(requests));
        _ = Track(execution);
        var presentation = await execution;
        if (_disposed || Workflow.IsClosing) return false;
        if (batch)
            presentation.ThrowIfUnreportedFailure(error => error is
                InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException);
        else
            presentation.ThrowIfUnreportedFailure();
        return presentation.Operation.Results.Any(item => item.Result);
    }

    /// <summary>Requests cancellation while the shared owner retains any admitted write until it completes.</summary>
    /// <param name="sender">The existing cancel command.</param>
    /// <param name="e">The native activation event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export?.Cancel();
}
