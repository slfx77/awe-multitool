using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Concurrency;
using Slfx77.Multitool.WinUI.Layout;

namespace AweMultitool;

/// <summary>Previews recovered pixels, audio or geometry while the independent scan retains its exact source handle.</summary>
public sealed partial class RecoveryTab
{
    private PresentationActivity? _previewActivity;
    private LatestOnlyJob? _previewJob;
    private Task _previewPermanentRetirement = Task.CompletedTask;
    private Task _previewRetirement = Task.CompletedTask;
    private RecoveryAssetRow? _previewRow;
    private int _previewVersion;

    /// <summary>Uses Shared's retained controls and one stable visibility lifetime for each preview kind.</summary>
    private void InitializePreview()
    {
        ImagePreview.SetPlaceholderKey("Recovery.Preview.Empty");
        ImagePreview.ChannelConversionFailed += OnPreviewChannelFailed;
        _previewActivity = new PresentationActivity(PreviewHost, OnPreviewDeactivated, OnPreviewActivated);
    }

    /// <summary>Retires the preceding media owner; only the latest selected occurrence may publish a preview.</summary>
    private void UpdateSelectedPreview()
    {
        var version = ++_previewVersion;
        _previewRow = null;
        ImagePreview.Clear();
        ImagePreview.Visibility = Visibility.Visible;
        var waveRetirement = RetireWavePreviewAsync();
        _previewPermanentRetirement = Task.WhenAll(_previewPermanentRetirement, RetireShapePreviewAsync());
        _previewRetirement = Task.WhenAll(_previewPermanentRetirement, waveRetirement);
        PreviewStatus.Visibility = Visibility.Collapsed;
        try { _previewJob?.Cancel(); }
        catch (Exception error) { PresentFailure(error); }
        if (_selected is { Source: not null, Asset.Kind: CarvedKind.Canvas } row && CanPreview(row, version))
            _ = PreparePreviewAsync(row, new CarvedCanvasPreviewRequest(row.Source.SourceHandle, row.Asset), version);
        else if (_selected is { Source: not null, Asset.Kind: CarvedKind.Wave } wave && CanPreview(wave, version))
            _ = PrepareWavePreviewAsync(wave,
                new CarvedWavePreviewRequest(wave.Source.SourceHandle, wave.Asset), version);
        else if (_selected is { Source: not null, Asset.Kind: CarvedKind.Shape } shape && CanPreview(shape, version))
            _ = PrepareShapePreviewAsync(shape,
                new CarvedShapePreviewRequest(shape.Source.SourceHandle, shape.Asset, shape.Source.SourcePath), version);
    }

    /// <summary>Checks original row/source ownership again after every asynchronous retirement boundary.</summary>
    /// <param name="row">The exact selected occurrence, independent of table projection or display language.</param>
    /// <param name="version">The selection lifetime captured before any work was admitted.</param>
    /// <returns>Whether the original selection and scan still own publication.</returns>
    private bool CanPreview(RecoveryAssetRow row, int version) =>
        !_disposed && _context is { IsClosing: false } && version == _previewVersion &&
        ReferenceEquals(row, _selected) && _previewActivity is { IsActive: true } &&
        row.Source is { } source && _scanResult is { } scan && scan.Sources.Contains(source);

    /// <summary>Serializes bounded decoding and leaves all source reads inside the shared job's awaited lifetime.</summary>
    /// <param name="row">The captured logical selection used to reject stale completion.</param>
    /// <param name="request">The original handle and occurrence captured before asynchronous retirement.</param>
    /// <param name="version">The original selection generation.</param>
    /// <returns>Completion after preparation, conditional publication and localized failure reporting.</returns>
    private async Task PreparePreviewAsync(RecoveryAssetRow row, CarvedCanvasPreviewRequest request, int version)
    {
        try
        {
            await _previewRetirement;
            if (!CanPreview(row, version)) return;
            ImagePreview.SetLoading(true);
            var job = _previewJob ??= new LatestOnlyJob(maximumConcurrency: 1);
            await job.RunOnContextAsync(token => AweOperations.PrepareCarvedCanvasAsync(request, token), image =>
            {
                if (!CanPreview(row, version)) return;
                ImagePreview.SetSource(image);
                _previewRow = row;
            });
        }
        catch (Exception error)
        {
            if (CanPreview(row, version)) PresentPreviewFailure(error);
        }
        finally
        {
            if (!_disposed && version == _previewVersion) ImagePreview.SetLoading(false);
        }
    }

    /// <summary>Stops source preparation and native presentation on departure while retaining completed previews.</summary>
    private void OnPreviewDeactivated()
    {
        _shapePresenter?.SetPresentationActive(false);
        _ = ObservePreviewRetirementAsync(RetirePreviewAsync(clear: false));
    }

    /// <summary>Restarts only canceled preparation; completed pixels, stopped/reset audio inputs and native camera state remain.</summary>
    private void OnPreviewActivated()
    {
        if (!_disposed && _shapeReady) _shapePresenter?.SetPresentationActive(true);
        if (!_disposed && !ReferenceEquals(_previewRow, _selected)) UpdateSelectedPreview();
    }

    /// <summary>Invalidates publication and retains the complete job drain before scan handles can be closed.</summary>
    /// <param name="clear">True for replacement or shutdown; navigation retains completed content while Shared stops/resets hidden playback.</param>
    /// <returns>All retired source preparation, channel work and native owners, including superseded requests.</returns>
    private Task RetirePreviewAsync(bool clear)
    {
        ++_previewVersion;
        var job = _previewJob;
        _previewJob = null;
        var retired = job?.DisposeAsync().AsTask() ?? Task.CompletedTask;
        _previewPermanentRetirement = Task.WhenAll(_previewPermanentRetirement, retired);
        var waveRetirement = clear || !_waveReady ? RetireWavePreviewAsync() : _waveRetirement;
        if (clear || !_shapeReady)
            _previewPermanentRetirement = Task.WhenAll(_previewPermanentRetirement, RetireShapePreviewAsync());
        try
        {
            if (clear)
            {
                _previewRow = null;
                ImagePreview.Clear();
                ImagePreview.Visibility = Visibility.Visible;
                PreviewStatus.Visibility = Visibility.Collapsed;
            }
            else ImagePreview.SetLoading(false);
        }
        catch (Exception error)
        {
            // Presentation cleanup must not detach the already-admitted source-read drain.
            _previewPermanentRetirement = Task.WhenAll(_previewPermanentRetirement, Task.FromException(error));
        }
        _previewPermanentRetirement = Task.WhenAll(_previewPermanentRetirement, ImagePreview.ChannelUpdate);
        _previewRetirement = Task.WhenAll(_previewPermanentRetirement, waveRetirement);
        return _previewRetirement;
    }

    /// <summary>Observes asynchronous navigation cleanup while retaining failures for source retirement and shutdown.</summary>
    /// <param name="retirement">The already published complete source-work drain.</param>
    /// <returns>Completion after reporting; permanent drains and the exact failed audio shutdown remain retained independently.</returns>
    private async Task ObservePreviewRetirementAsync(Task retirement)
    {
        try { await retirement; }
        catch (Exception error) { PresentFailure(error); }
    }

    /// <summary>Displays a bounded preview restriction without changing scan findings or export availability.</summary>
    /// <param name="error">The current preparation or channel-conversion failure.</param>
    private void PresentPreviewFailure(Exception error)
    {
        try
        {
            if (error is LocalizedPreviewException localized)
                UiText.Bind(PreviewStatus, TextBlock.TextProperty, localized.ResourceKey);
            else
                UiText.Bind(PreviewStatus, TextBlock.TextProperty, "Recovery.Preview.Failed", error.Message);
            PreviewStatus.Visibility = Visibility.Visible;
            if (!IsExpectedFailure(error)) _context?.Window.ReportFailure(nameof(RecoveryTab), error);
        }
        catch (Exception reportingError) { _retirementFailures.Add(new AggregateException(error, reportingError)); }
    }

    /// <summary>Reports current Shared channel failures through the same localized preview status.</summary>
    /// <param name="sender">The existing Shared image control.</param>
    /// <param name="error">The current channel failure, already guarded against stale conversion by Shared.</param>
    private void OnPreviewChannelFailed(object? sender, Exception error)
    {
        if (!_disposed) PresentPreviewFailure(error);
    }
}
