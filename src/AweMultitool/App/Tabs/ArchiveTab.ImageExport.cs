using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.WinUI.Localization;
using Slfx77.Multitool.WinUI.Operations;

namespace AweMultitool;

/// <summary>Publishes the last successful authored image independently of original-entry extraction and display channels.</summary>
public sealed partial class ArchiveTab
{
    private readonly Button _exportDisplayedImage = new() { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left };
    private DisplayedArchiveImage? _displayedImage;
    private ExportJobPresenter<PreparedImageExportRequest, bool>? _imageExportJobs;

    /// <summary>Pairs immutable decoded pixels with their exact source occurrence and successfully displayed frame/mip.</summary>
    /// <param name="Image">The original RGBA allocation, retained without mutation.</param>
    /// <param name="Entry">The catalog occurrence whose preplanned export path preserves duplicate naming.</param>
    /// <param name="Snapshot">The exact source generation owning the occurrence.</param>
    /// <param name="Frame">The successful zero-based authored frame.</param>
    /// <param name="Mip">The successful zero-based authored mip.</param>
    private sealed record DisplayedArchiveImage(CanvasImage Image, ArchiveCatalogEntry Entry,
        BrowserSnapshot Snapshot, int Frame, int Mip);

    /// <summary>Adds a contextual native command beside the image status without changing the checked-original export commands.</summary>
    /// <param name="panel">The existing wrapping image-status stack.</param>
    private void InitializeImageExportButton(StackPanel panel)
    {
        ConfigureButton(_exportDisplayedImage, "Archive.ExportDisplayedImage", "Archive.ExportDisplayedImage", ExportDisplayedImage_Click);
        UiText.Bind(_exportDisplayedImage, AutomationProperties.HelpTextProperty, "Archive.ExportDisplayedImage.ToolTip");
        var tip = new ToolTip();
        UiText.Bind(tip, ContentControl.ContentProperty, "Archive.ExportDisplayedImage.ToolTip");
        ToolTipService.SetToolTip(_exportDisplayedImage, tip);
        _exportDisplayedImage.IsEnabled = false;
        panel.Children.Add(_exportDisplayedImage);
    }

    /// <summary>Creates a typed PNG job borrowing the existing serialized Files export controls.</summary>
    /// <param name="localization">The window's existing live display-language owner.</param>
    private void BindImageExport(LocalizationController localization)
    {
        _imageExportJobs = new ExportJobPresenter<PreparedImageExportRequest, bool>(new TextureExportOperation(),
            _exportProgress, _exportStatus, _cancelExport, localization, static written => written);
        if (ToolTipService.GetToolTip(_exportDisplayedImage) is ToolTip tip)
            Slfx77.Multitool.WinUI.Localization.Localization.SetContext(tip, localization);
    }

    /// <summary>Retains only pixels whose image and selectors were successfully installed by the current source preview.</summary>
    /// <param name="image">The decoder's original RGBA, before channel visualization.</param>
    /// <param name="result">The successful authored subresource identity.</param>
    /// <param name="entry">The admitted occurrence captured before native image controls were updated.</param>
    /// <param name="snapshot">The corresponding source generation captured before those updates.</param>
    private void CaptureDisplayedImage(CanvasImage image, ArchivePreviewResult result,
        ArchiveCatalogEntry? entry, BrowserSnapshot? snapshot)
    {
        _displayedImage = entry is not null && snapshot is not null && ReferenceEquals(entry, _focused) &&
            ReferenceEquals(snapshot, CurrentSelectionSnapshot())
            ? new DisplayedArchiveImage(image, entry, snapshot, result.FrameIndex, result.Level) : null;
        RefreshDisplayedImageExport();
    }

    /// <summary>Admits only the current successful capture; an in-flight or failed subresource never relabels its pixels.</summary>
    /// <returns>Whether the retained source occurrence still owns the visible image.</returns>
    private bool HasDisplayedImage() => !_disposed && _workflowContext is { IsClosing: false } &&
        _displayedImage is { } displayed && ReferenceEquals(displayed.Entry, _focused) &&
        ReferenceEquals(displayed.Snapshot, CurrentSelectionSnapshot()) && _image.Visibility == Visibility.Visible;

    /// <summary>Updates contextual availability while both export kinds share the same exclusive command lifetime.</summary>
    private void RefreshDisplayedImageExport()
    {
        var available = HasDisplayedImage();
        _exportDisplayedImage.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        _exportDisplayedImage.IsEnabled = available && !_exportActions.IsBusy &&
            _exportJobs?.IsRunning != true && _imageExportJobs?.IsRunning != true;
    }

    /// <summary>Captures pixels, source and selectors before command admission can update controls or open a picker.</summary>
    /// <param name="sender">The contextual PNG command.</param>
    /// <param name="args">The native activation event.</param>
    private async void ExportDisplayedImage_Click(object sender, RoutedEventArgs args)
    {
        if (!HasDisplayedImage() || _displayedImage is not { } displayed || _exportActions.IsBusy) return;
        await _exportActions.RunAsync(() => ExportDisplayedImageAsync(displayed));
    }

    /// <summary>Exports captured authored RGBA with an independent token and retains its original source through job retirement.</summary>
    /// <param name="displayed">The successful frame/mip captured before the first asynchronous boundary.</param>
    /// <returns>Completion after picking, atomic PNG publication and original source retirement.</returns>
    /// <remarks>Source changes do not retarget admitted pixels. Channel, zoom and subsequent frame selections have no effect on this request.</remarks>
    private async Task ExportDisplayedImageAsync(DisplayedArchiveImage displayed)
    {
        await RetryFailedArchiveModelInputOwnerAsync();
        Exception? failure = null;
        try { await ExportDisplayedImageCoreAsync(displayed, error => failure = error); }
        catch (Exception error) { failure = failure is null ? error : new AggregateException(failure, error); }
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>Runs the captured PNG export while retaining its primary failure before untransferred source cleanup.</summary>
    /// <param name="displayed">The original successful image and source occurrence captured by the command.</param>
    /// <param name="retainFailure">Keeps the processing or presentation failure if source cleanup also fails.</param>
    /// <returns>Completion after picking, publication and source release, including early cancellation paths.</returns>
    private async Task ExportDisplayedImageCoreAsync(DisplayedArchiveImage displayed, Action<Exception> retainFailure)
    {
        if (_disposed || _workflowContext is not { IsClosing: false } context ||
            _imageExportJobs is not { IsRunning: false } export) return;
        // The job can return a failed input owner; retain its lease independently of presentation failure reporting.
        IAsyncDisposable? lease = _previewInputs.Own(displayed.Snapshot.AcquireLease());
        using var cancellation = new CancellationTokenSource();
        _exportCancellation = cancellation;
        try
        {
            var name = TextureExportOperation.SubresourceName(displayed.Entry.ExportPath, displayed.Frame, displayed.Mip);
            // Do not let an earlier original-entry admission retain authority over the shared status controls.
            _exportJobs?.ClearPresentation();
            ClearModelExportPresentation();
            RefreshExportControls();
            var output = await _exportDestination.CaptureAsync(() => context.Window.PickFolderAsync(),
                () => !_disposed && !context.IsClosing);
            if (output is null || _disposed || context.IsClosing) return;
            if (cancellation.IsCancellationRequested)
            {
                UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.ImageExportCanceled");
                return;
            }
            var request = new PreparedImageExportRequest(displayed.Image, name, output);
            var status = new ExportStatusText<PreparedImageExportRequest, bool>(
                _ => DocumentText.Resource("Archive.ImageExportRunning", name + ".png"),
                _ => DocumentText.Resource("Archive.ImageExportRunning", name + ".png"),
                (result, _) => ImageExportTerminal(result, name + ".png"));
            var execution = export.RunAsync(new SequentialOperationRequest<PreparedImageExportRequest, bool>([request]),
                status, inputOwner: lease, cancellationToken: CancellationToken.None);
            lease = null;
            var presentation = await execution;
            presentation.ThrowIfUnreportedFailure();
        }
        catch (Exception error) { retainFailure(error); }
        finally
        {
            if (ReferenceEquals(_exportCancellation, cancellation)) _exportCancellation = null;
            if (lease is not null) await lease.DisposeAsync();
        }
    }

    /// <summary>Shows committed success or the original failure through the existing live-localized job presenter.</summary>
    /// <param name="result">The result after pixels and source ownership have retired.</param>
    /// <param name="name">The captured relative output name, independent of current selection.</param>
    /// <returns>An immutable caption resolved by the current window language.</returns>
    private static DocumentText ImageExportTerminal(OperationJobResult<PreparedImageExportRequest, bool> result, string name)
    {
        var error = result.ExecutionFailure ?? result.CancellationFailure ?? result.CleanupFailure;
        if (result.Outcome == OperationJobOutcome.Faulted && error is not null) return DocumentText.Raw(error.Message);
        return DocumentText.Resource(result.Outcome == OperationJobOutcome.Canceled
            ? "Archive.ImageExportCanceled" : "Archive.ImageExportComplete", name);
    }
}
