using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Operations;
using Microsoft.UI.Xaml;

namespace AweMultitool;

/// <summary>
///     The export pane runs captured images through the shared job and PNG publication path,
///     retaining the same output tree as the <c>canvas</c> verb.
/// </summary>
public sealed partial class TexturesTab
{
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
    /// <remarks>Source navigation does not cancel accepted exports. Existing batch decode failures remain skipped results; unexpected and prepared-image failures keep their original failure reporting.</remarks>
    private async Task ExportAsync(IReadOnlyList<CanvasRef> items, CanvasImage? preparedImage = null)
    {
        if (items.Count == 0) return;
        var folder = await Workflow.Window.PickFolderAsync();
        if (folder is null || _disposed || Workflow.IsClosing) return;

        // Keep the batch's independent handle cache alive until the shared job has drained.
        await using var cache = new TextureSourceCache();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = items
            .OrderBy(item => item.SourcePath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Offset)
            .Select(item => new TextureExportRequest(item, folder, cache, taken, preparedImage));
        var request = new SequentialOperationRequest<TextureExportRequest, bool>(ordered);
        var export = _export ?? throw new InvalidOperationException("The texture export presenter has not been bound to its window.");
        var presentation = await export.RunAsync(request, inputOwner: cache, cancellationToken: CancellationToken.None);
        if (_disposed || Workflow.IsClosing) return;
        presentation.ThrowIfUnreportedFailure(error => preparedImage is null && error is
            IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException);
    }
}
