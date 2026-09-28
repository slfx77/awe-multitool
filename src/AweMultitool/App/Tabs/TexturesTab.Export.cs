using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.WinUI.Operations;
using Microsoft.UI.Xaml;

namespace AweMultitool;

/// <summary>
///     The export pane runs captured images through the shared job and PNG publication path,
///     retaining the same output tree as the <c>canvas</c> verb.
/// </summary>
public sealed partial class TexturesTab
{
    /// <summary>Updates the retained destination through the shared picker owner while this pane remains usable.</summary>
    /// <param name="sender">The shared destination's native browse command.</param>
    /// <param name="e">The native activation event.</param>
    private async void BrowseExportDestination_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureStatus(() => !_disposed);
        try
        {
            await ExportDestination.PickAsync(Workflow.Window.PickFolderAsync,
                () => !_disposed && !Workflow.IsClosing);
        }
        catch (Exception error)
        {
            status.ReportFailure(nameof(TexturesTab), error);
        }
    }

    /// <summary>Exports the selected image and attributes late failures to the source captured before the output picker.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            var selected = _selected;
            if (selected is null)
            {
                return;
            }

            // Capture preview pixels before the picker, but serialize their write with every other export.
            await ExportAsync([selected], _selectedImage);
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(TexturesTab), ex);
        }
    }

    /// <summary>Exports the visible image references through the existing job with captured failure authority.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportShown_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            await ExportAsync([.. _gallery.Select(item => item.Reference)]);
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(TexturesTab), ex);
        }
    }

    /// <summary>Exports the current indexed image references while retaining their initiating source for failure presentation.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            await ExportAsync([.. _catalogue.SelectMany(source => source.Live)]);
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(TexturesTab), ex);
        }
    }

    /// <summary>Requests cancellation of the latest admitted export without changing the browser selection.</summary>
    /// <param name="sender">The existing cancel command.</param>
    /// <param name="e">The native activation event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export?.Cancel();

    /// <summary>Captures the output plan and runs it through the shared serialized owner.</summary>
    /// <param name="items">The selected, visible or complete reference snapshot captured before the picker.</param>
    /// <param name="preparedImage">Optional preview pixels for the single selected image, retained across source replacement.</param>
    /// <returns>Completion after writes retire and the current result has been presented.</returns>
    /// <remarks>Source replacement during the picker rejects admission; admitted exports retain their source and independent decoder through completion. Expected item failures retain their paths and errors while later items continue; cancellation and unexpected failures stop the shared job.</remarks>
    private async Task ExportAsync(IReadOnlyList<CanvasRef> items, CanvasImage? preparedImage = null)
    {
        if (items.Count == 0) return;
        await using var sourceLease = _folder?.AcquireCurrent();
        if (sourceLease is null || sourceLease.Snapshot.CancellationToken != _sourceCancellation ||
            sourceLease.Snapshot.CancellationToken.IsCancellationRequested) return;
        var sourceRoot = Workflow.Workspace.Folder;
        var folder = await ExportDestination.CaptureAsync(Workflow.Window.PickFolderAsync,
            () => !_disposed && !Workflow.IsClosing);
        if (folder is null || _disposed || Workflow.IsClosing || _folder?.IsCurrent(sourceLease.Snapshot) != true) return;

        // Keep the batch's independent handle cache alive until the shared job has drained.
        await using var cache = new TextureSourceCache();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = items
            .OrderBy(item => item.SourcePath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Offset)
            .Select(item => new TextureExportRequest(item, folder, cache, taken, preparedImage, SkipExpectedFailures: false));
        var request = new SequentialOperationRequest<TextureExportRequest, OperationAttempt<bool>>(ordered);
        var export = _export ?? throw new InvalidOperationException("The texture export presenter has not been bound to its window.");
        var presentation = await export.RunAsync(request,
            RecoverableExportStatus.Create<TextureExportRequest, bool>(static written => written,
                input => ExportInputName(input, sourceRoot)),
            inputOwner: cache, cancellationToken: CancellationToken.None);
        if (_disposed || Workflow.IsClosing) return;
        presentation.ThrowIfUnreportedFailure();
    }

    /// <summary>Retains the captured input's path and container offset in each reported failure.</summary>
    /// <param name="request">The original source occurrence retained by the terminal job result.</param>
    /// <param name="sourceRoot">The source root captured before the destination picker.</param>
    /// <returns>A relative image path or a container path with its image name and byte offset.</returns>
    private static string ExportInputName(TextureExportRequest request, string? sourceRoot)
    {
        var reference = request.Reference;
        var path = sourceRoot is null ? reference.SourcePath : Path.GetRelativePath(sourceRoot, reference.SourcePath);
        return reference.Origin == CanvasOrigin.LooseFile ? path : $"{path}::{reference.Name} @0x{reference.Offset:X}";
    }
}
