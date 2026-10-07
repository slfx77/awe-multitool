using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.WinUI.Operations;
using Slfx77.Multitool.WinUI.Workflows;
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
        if (_disposed || _workflowContext is not { IsClosing: false } context) return;
        await _destinationActions.RunAsync(async () =>
        {
            await ExportDestination.PickAsync(context.Window.PickFolderAsync,
                () => !_disposed && !context.IsClosing);
        });
    }

    /// <summary>Exports the selected image and attributes late failures to the source captured before the output picker.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing || _exportActions.IsBusy) return;
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            var selected = _selected;
            if (selected is null)
            {
                return;
            }

            // Capture preview pixels before the picker, but serialize their write with every other export.
            await RunTextureExportAsync([selected], _selectedImage);
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(TexturesTab), ex);
        }
    }

    /// <summary>Captures the last successfully displayed pixels and their original occurrence before opening the picker.</summary>
    /// <param name="sender">The explicit displayed frame or mip export command.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportCurrentSubresource_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing || _exportActions.IsBusy || _displayedTexture is not { } displayed ||
            !CanExportDisplayedTexture(displayed)) return;
        var status = Workflow.CaptureSourceStatus(displayed.Snapshot);
        try
        {
            await RunTextureExportAsync([displayed.Reference], displayed.Image,
                (displayed.FrameIndex, displayed.MipLevel));
        }
        catch (Exception error) { status.ReportFailure(nameof(TexturesTab), error); }
    }

    /// <summary>Exports the visible image references through the existing job with captured failure authority.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportShown_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing || _exportActions.IsBusy) return;
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            await RunTextureExportAsync([.. _gallery.Select(item => item.Reference)]);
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
        if (_disposed || Workflow.IsClosing || _exportActions.IsBusy) return;
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            await RunTextureExportAsync([.. _catalogue.SelectMany(source => source.Live)]);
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

    /// <summary>Captures source authority before the shared owner can update controls or open the destination picker.</summary>
    /// <param name="items">The original selected, shown, complete or checked occurrence snapshot.</param>
    /// <param name="preparedImage">Optional captured pixels for one occurrence, paired with an explicit identity for subresource export.</param>
    /// <param name="subresource">Explicit displayed frame and mip identity, or null for the unchanged base-image actions.</param>
    /// <returns>The complete command, including picking, processing, presentation and source cleanup.</returns>
    private Task RunTextureExportAsync(IReadOnlyList<CanvasRef> items, CanvasImage? preparedImage = null,
        (int FrameIndex, int MipLevel)? subresource = null)
    {
        if (items.Count == 0 || _exportActions.IsBusy || _disposed || _workflowContext is not { IsClosing: false } context ||
            context.Workspace.Session.Current is not { } snapshot || !CanExportSource(snapshot)) return Task.CompletedTask;
        var sourceRoot = context.Workspace.Folder;
        var status = WindowWorkflowContext.CaptureStatus(context.CaptureSourceStatus(snapshot),
            () => CanExportSource(snapshot));
        return _exportActions.RunAsync(async () =>
        {
            try { await ExportAsync(items, preparedImage, snapshot, sourceRoot, subresource); }
            catch (OperationCanceledException) { /* Explicit job cancellation preserves completed outputs. */ }
            catch (Exception error) when (!_disposed) { status.ReportFailure(nameof(TexturesTab), error); }
        });
    }

    /// <summary>Retains the source before resolving the output path and runs the captured plan through the existing presenter.</summary>
    /// <param name="items">The selected, visible or complete reference snapshot captured before the picker.</param>
    /// <param name="preparedImage">Optional preview pixels for the single selected image, retained across source replacement.</param>
    /// <param name="snapshot">The exact catalog generation captured before command admission.</param>
    /// <param name="sourceRoot">The captured root used to describe failures without consulting a replacement source.</param>
    /// <param name="subresource">The optional displayed frame and mip captured with the exact prepared pixels.</param>
    /// <returns>Completion after writes retire and the current result has been presented.</returns>
    /// <remarks>Source replacement during the picker rejects admission; admitted exports retain their source and independent decoder through completion. Expected item failures retain their paths and errors while later items continue; cancellation and unexpected failures stop the shared job.</remarks>
    private async Task ExportAsync(IReadOnlyList<CanvasRef> items, CanvasImage? preparedImage,
        BrowserSnapshot snapshot, string? sourceRoot, (int FrameIndex, int MipLevel)? subresource)
    {
        if (!CanExportSource(snapshot)) return;
        await using var sourceLease = snapshot.AcquireLease();
        var folder = await ExportDestination.CaptureAsync(Workflow.Window.PickFolderAsync,
            () => CanExportSource(snapshot));
        if (folder is null || !CanExportSource(snapshot)) return;

        // Keep the batch's independent handle cache alive until the shared job has drained.
        TextureSourceCache? inputOwner = new();
        try
        {
            var cache = inputOwner;
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ordered = items
                .OrderBy(item => item.SourcePath, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Offset)
                .Select(item => new TextureExportRequest(item, folder, cache, taken, preparedImage,
                    SkipExpectedFailures: false, Subresource: subresource));
            var request = new SequentialOperationRequest<TextureExportRequest, OperationAttempt<bool>>(ordered);
            var export = _export ?? throw new InvalidOperationException("The texture export presenter has not been bound to its window.");
            var execution = export.RunAsync(request,
                RecoverableExportStatus.Create<TextureExportRequest, bool>(static written => written,
                    input => ExportInputName(input, sourceRoot)),
                inputOwner: inputOwner, cancellationToken: CancellationToken.None);
            inputOwner = null;
            var presentation = await execution;
            presentation.ThrowIfUnreportedFailure();
        }
        finally
        {
            if (inputOwner is not null) await inputOwner.DisposeAsync();
        }
    }

    /// <summary>Rejects obsolete catalog handles before or during destination resolution without canceling admitted exports.</summary>
    /// <param name="snapshot">The original catalog generation captured before shared command admission.</param>
    /// <returns>Whether this exact source can still admit a new export.</returns>
    private bool CanExportSource(BrowserSnapshot snapshot) => !_disposed && !Workflow.IsClosing &&
        snapshot.CancellationToken == _sourceCancellation && !snapshot.CancellationToken.IsCancellationRequested &&
        _folder?.IsCurrent(snapshot) == true;

    /// <summary>Admits only pixels already presented for the unchanged selected occurrence and catalog generation.</summary>
    /// <param name="displayed">The successful display capture, independent of pending selector choices.</param>
    /// <returns>Whether the capture still describes this pane's usable display.</returns>
    private bool CanExportDisplayedTexture(DisplayedTexture displayed) =>
        ReferenceEquals(_selected, displayed.Reference) && CanExportSource(displayed.Snapshot);

    /// <summary>Serializes all export actions while leaving checks, browsing, filtering and preview selection independent.</summary>
    private void RefreshExportAvailability()
    {
        if (!_constructed || _disposed || _workflowContext is null) return;
        var available = !_exportActions.IsBusy && Workflow.Workspace.Session.Current is { } snapshot && CanExportSource(snapshot);
        ExportSelectedButton.IsEnabled = available && _selected is not null;
        ExportCurrentSubresourceButton.IsEnabled = available && _displayedTexture is { } displayed &&
            CanExportDisplayedTexture(displayed);
        ExportContainerButton.IsEnabled = available && _gallery.Count > 0;
        ExportAllButton.IsEnabled = available && _catalogue.Any(source => source.Live.Count > 0);
        ExportCheckedButton.IsEnabled = available && HasCurrentChecks && _checks!.SelectedCount > 0;
    }

    /// <summary>Reports live destination-picker and owner-callback errors; the owner retains failures during shutdown.</summary>
    /// <param name="error">The original operation or callback failure.</param>
    private void ReportExportCommandFailure(Exception error)
    {
        if (!_disposed && _workflowContext is { IsClosing: false } context)
            context.Window.ReportFailure(nameof(TexturesTab), error);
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
