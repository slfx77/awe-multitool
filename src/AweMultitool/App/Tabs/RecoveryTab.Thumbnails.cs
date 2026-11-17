using System.Globalization;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Settings;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.WinUI.Images;
using Slfx77.Multitool.WinUI.Layout;

namespace AweMultitool;

/// <summary>Adapts independent recovered ranges to the existing shared gallery worker, cache and view preferences.</summary>
public sealed partial class RecoveryTab
{
    private ApplicationThumbnailCache? _thumbnailCache;
    private ThumbnailLoader<RecoveryAssetRow>? _thumbnails;
    private double _thumbnailScale;
    private Task _thumbnailScaleRefresh = Task.CompletedTask;
    private Task _thumbnailScaleWork = Task.CompletedTask;
    private CarveScanResult? _thumbnailScan;
    private PresentationActivity? _thumbnailActivity;
    private Task _thumbnailRetirement = Task.CompletedTask;
    private Task _viewSettingsInitialization = Task.CompletedTask;
    private AudioPreviewSelection? _failedThumbnailInput;
    private Exception? _thumbnailCleanupFailure;
    private int _thumbnailCleanupRetryStarted;

    /// <summary>Borrows the window's existing per-application cache before any recovered image is requested.</summary>
    /// <param name="cache">The same 512 MiB cache already used by Files, Audio, Textures and Models.</param>
    /// <exception cref="InvalidOperationException">Another cache was previously assigned.</exception>
    internal void ConfigureThumbnailCache(ApplicationThumbnailCache cache)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_thumbnailCache is not null && !ReferenceEquals(_thumbnailCache, cache))
            throw new InvalidOperationException("Recovery's thumbnail cache is already assigned.");
        _thumbnailCache = cache;
    }

    /// <summary>Observes only the existing browser's presentation lifetime; preview playback keeps its separate owner.</summary>
    private void InitializeRecoveryThumbnails()
    {
        RecoveryGallery.ThumbnailRequested += OnRecoveryThumbnailRequested;
        RecoveryGallery.ThumbnailScaleChanged += OnRecoveryThumbnailScaleChanged;
        _thumbnailActivity = new PresentationActivity(RecoveryGallery,
            OnRecoveryThumbnailsDeactivated, OnRecoveryThumbnailsActivated);
    }

    /// <summary>Initializes the shared selector using the application's existing workflow settings file.</summary>
    /// <param name="context">The already bound window; no source or panel-layout preference is created here.</param>
    private async Task InitializeRecoveryViewSettingsAsync(WindowWorkflowContext context)
    {
        try
        {
            var path = Path.Combine(Path.GetDirectoryName(SettingsLocation.ForApplication("AweMultitool"))!, "workflow.json");
            await SearchToolbar.InitializeAsync(RecoveryGallery, context.Window.Localization,
                new BrowserViewSettings(new WorkflowSettingsStore(path), "Recovery"));
        }
        catch (Exception error) { OnRecoveryViewSettingsFailed(this, error); }
    }

    /// <summary>Reports preference failures through the retained window without changing source or selection.</summary>
    private void OnRecoveryViewSettingsFailed(object? sender, Exception error)
    {
        if (!_disposed) _context?.Window.ReportFailure(nameof(RecoveryTab), error);
    }

    /// <summary>Admits only realized rows from the currently retained independent scan.</summary>
    /// <param name="sender">The shared gallery.</param><param name="tile">The exact occurrence being realized.</param>
    private void OnRecoveryThumbnailRequested(object? sender, ThumbnailTile tile)
    {
        if (_disposed || _context is not { IsClosing: false } || _thumbnailActivity is not { IsActive: true } ||
            _thumbnailScan is not { } scan || !ReferenceEquals(scan, _scanResult) ||
            tile is not RecoveryAssetRow { CanRequestThumbnail: true, IsRealized: true } row ||
            !ReferenceEquals(row.ThumbnailScan, scan) || !_thumbnailRetirement.IsCompletedSuccessfully ||
            !_thumbnailScaleRefresh.IsCompleted ||
            Volatile.Read(ref _failedThumbnailInput) is not null) return;
        try { (_thumbnails ?? CreateRecoveryThumbnailLoader()).Request(row); }
        catch (Exception error) { PresentFailure(error); }
    }

    /// <summary>Starts one bounded worker borrowing the scan handles until its awaited retirement completes.</summary>
    private ThumbnailLoader<RecoveryAssetRow> CreateRecoveryThumbnailLoader()
    {
        var scale = RecoveryGallery.ThumbnailScale;
        var producer = new CarvedThumbnailProducer(_thumbnailCache);
        var loader = new ThumbnailLoader<RecoveryAssetRow>(DispatcherQueue,
            Math.Max(1, (int)Math.Round(ThumbnailGallery.ThumbnailCellDips * scale)), scale);
        try
        {
            // The synchronous callback runs only inside Shared's dedicated bounded thumbnail worker.
            loader.BeginContentSession((row, pixels, token) =>
                ProduceRecoveryThumbnailAsync(producer, row, pixels, token).GetAwaiter().GetResult());
            _thumbnails = loader;
            _thumbnailScale = scale;
            return loader;
        }
        catch
        {
            _thumbnailRetirement = Task.WhenAll(_thumbnailRetirement, loader.DisposeAsync().AsTask());
            throw;
        }
    }

    /// <summary>Obtains cached canvas pixels or original WAVE metadata/artwork without opening any player.</summary>
    /// <param name="producer">The portable canvas cache adapter.</param>
    /// <param name="row">The original recovered occurrence and borrowed source handle.</param>
    /// <param name="pixels">The common gallery's device-pixel extent.</param>
    /// <param name="token">The worker's cancellation, drained before source disposal.</param>
    /// <returns>Independent pixels and metadata; Shape and failed-source rows never enter this callback.</returns>
    private async Task<ThumbnailContent?> ProduceRecoveryThumbnailAsync(CarvedThumbnailProducer producer,
        RecoveryAssetRow row, int pixels, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _failedThumbnailInput) is not null)
            throw new InvalidOperationException("Recovery thumbnail input cleanup is incomplete.", _thumbnailCleanupFailure);
        var source = row.Source!;
        var asset = row.Asset!;
        if (asset.Kind == CarvedKind.Canvas)
            return new ThumbnailContent(producer.Produce(source, asset, pixels, token));

        MediaFileMetadata metadata = new(null, 1, 0);
        AudioPreviewSelection? prepared = null;
        ThumbnailContent? content;
        InvalidOperationException? cleanupFailure = null;
        try
        {
            // Large sounds retain useful timing without writing a source-sized temporary artwork input.
            if (asset.Length <= 0 || asset.Length > ArchiveThumbnailProducer.MaximumMediaBytes)
            {
                using var range = new ReadOnlyFileRangeStream(source.SourceHandle, asset.Offset, asset.Length);
                metadata = new MediaFileMetadata(WaveFile.Read(range, token).DisplayDuration, 1, 0);
                return new ThumbnailContent(null, mediaMetadata: metadata);
            }
            prepared = await new CarvedWavePreviewOperation().ExecuteAsync(
                new CarvedWavePreviewRequest(source.SourceHandle, asset), token).ConfigureAwait(false);
            metadata = new MediaFileMetadata(prepared.Wave?.DisplayDuration, 1, 0);
            var occurrence = string.Create(CultureInfo.InvariantCulture,
                $"recovery:{asset.Offset}:{asset.Length}:{(int)asset.Kind}:{(int)asset.Origin}");
            var identity = new AssetReference(source.SourcePath, row.DisplayName, occurrence);
            var input = new MediaDecoderInput(prepared.File.FilePath, row.DisplayName, identity);
            content = await AudioArtworkProducer.ReadPreparedAsync(input, metadata, pixels, _thumbnailCache, token)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or
                                          NotSupportedException or TimeoutException or System.Runtime.InteropServices.COMException)
        {
            token.ThrowIfCancellationRequested();
            content = new ThumbnailContent(null,
                [DocumentText.Raw(error.Message[..Math.Min(error.Message.Length, 2048)])], metadata);
        }
        finally
        {
            if (prepared is not null)
            {
                try { await prepared.DisposeAsync().ConfigureAwait(false); }
                catch (Exception error)
                {
                    // This worker is serial. Publish the failure before its owner, then reject every
                    // later callback until the dispatcher drains it and makes one cleanup retry.
                    _thumbnailCleanupFailure = error;
                    Volatile.Write(ref _failedThumbnailInput, prepared);
                    var failure = new InvalidOperationException("Recovery thumbnail input cleanup failed.", error);
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (!_disposed) PresentFailure(failure);
                        _ = ObserveRecoveryThumbnailRetirementAsync();
                    });
                    cleanupFailure = failure;
                }
            }
        }
        // Publish no successful artwork after cleanup failure. An active decoder exception still
        // propagates unchanged; the separately retained cleanup failure remains observable at retirement.
        if (cleanupFailure is not null) throw cleanupFailure;
        return content;
    }

    /// <summary>Detaches the worker synchronously and retains its entire drain before original handles may close.</summary>
    private Task RetireRecoveryThumbnailsAsync()
    {
        var loader = _thumbnails;
        _thumbnails = null;
        if (loader is not null)
            _thumbnailRetirement = DrainRecoveryThumbnailsAsync(_thumbnailRetirement, loader);
        return _thumbnailRetirement;
    }

    /// <summary>Refreshes only recovered artwork, keeping the independently retained scan and preview.</summary>
    private void OnRecoveryThumbnailScaleChanged(object? sender, EventArgs args)
    {
        if (_disposed || _thumbnailScan is not { } scan || !_thumbnailScaleRefresh.IsCompleted ||
            (_thumbnails is not null && _thumbnailScale == RecoveryGallery.ThumbnailScale))
        {
            return;
        }
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _thumbnailScaleRefresh = completion.Task;
        _thumbnailScaleWork = _thumbnailScaleWork.IsCompletedSuccessfully ? completion.Task :
            Task.WhenAll(_thumbnailScaleWork, completion.Task);
        _ = RefreshRecoveryThumbnailScaleAsync(scan, completion);
    }

    /// <summary>Drains borrowed range reads before requeuing the same realized rows at the latest scale.</summary>
    private async Task RefreshRecoveryThumbnailScaleAsync(CarveScanResult scan, TaskCompletionSource completion)
    {
        try
        {
            var rows = _rows.ToArray();
            var retirement = RetireRecoveryThumbnailsAsync();
            foreach (var row in rows)
            {
                if (_disposed || !ReferenceEquals(scan, _thumbnailScan))
                {
                    break;
                }
                row.Reset();
            }
            await retirement;
            foreach (var row in rows)
            {
                if (_disposed || _context is not { IsClosing: false } || !ReferenceEquals(scan, _thumbnailScan) ||
                    !ReferenceEquals(scan, _scanResult) || _thumbnailActivity is not { IsActive: true } ||
                    Volatile.Read(ref _failedThumbnailInput) is not null)
                {
                    break;
                }
                if (row.IsRealized && row.CanRequestThumbnail && ReferenceEquals(row.ThumbnailScan, scan))
                {
                    (_thumbnails ?? CreateRecoveryThumbnailLoader()).Request(row);
                }
            }
            completion.TrySetResult();
            if (!_disposed && _thumbnails is not null && _thumbnailScale != RecoveryGallery.ThumbnailScale)
            {
                OnRecoveryThumbnailScaleChanged(RecoveryGallery, EventArgs.Empty);
            }
        }
        catch (Exception error)
        {
            // This marker joins UI work; failed owners remain in the separate retirement barrier.
            completion.TrySetResult();
            if (!_disposed && ReferenceEquals(scan, _thumbnailScan))
            {
                try { PresentFailure(error); }
                catch (Exception reportingFailure) { System.Diagnostics.Debug.WriteLine(reportingFailure); }
            }
        }
    }

    /// <summary>Retries one failed prepared-file owner only after all callbacks have released their borrowed ranges.</summary>
    /// <param name="previous">Every preceding loader retirement retained by this pane.</param>
    /// <param name="loader">The detached current worker, with further UI admission already stopped.</param>
    /// <returns>Completion after the worker drains and any retained input gets its single cleanup retry.</returns>
    /// <exception cref="AggregateException">Original input cleanup and its retirement retry both failed.</exception>
    private async Task DrainRecoveryThumbnailsAsync(Task previous, ThumbnailLoader<RecoveryAssetRow> loader)
    {
        await Task.WhenAll(previous, loader.DisposeAsync().AsTask());
        if (Volatile.Read(ref _failedThumbnailInput) is not { } input ||
            Interlocked.CompareExchange(ref _thumbnailCleanupRetryStarted, 1, 0) != 0) return;
        var original = _thumbnailCleanupFailure ?? new InvalidOperationException("Recovery thumbnail input cleanup failed.");
        _retirementFailures.Add(original);
        try { await input.DisposeAsync(); }
        catch (Exception retryFailure)
        {
            // Keep the one original owner reachable when storage remains unavailable.
            throw new AggregateException("Recovery thumbnail input cleanup retry failed.", original, retryFailure);
        }
        Volatile.Write(ref _failedThumbnailInput, null);
        _thumbnailCleanupFailure = null;
        Interlocked.Exchange(ref _thumbnailCleanupRetryStarted, 0);
    }

    /// <summary>Cancels hidden browser work without touching central preview playback or scan ownership.</summary>
    private void OnRecoveryThumbnailsDeactivated() => _ = ObserveRecoveryThumbnailRetirementAsync();

    /// <summary>Observes cancellation failures immediately while retaining the task for source replacement and shutdown.</summary>
    private async Task ObserveRecoveryThumbnailRetirementAsync()
    {
        try { await RetireRecoveryThumbnailsAsync(); }
        catch (Exception error) { if (!_disposed) PresentFailure(error); }
    }

    /// <summary>Resumes only visible artwork requests after the preceding worker has finished.</summary>
    private void OnRecoveryThumbnailsActivated() => _ = ResumeRecoveryThumbnailsAsync();

    /// <summary>Reuses realized row objects after visibility changes without selecting a preview or restarting playback.</summary>
    private async Task ResumeRecoveryThumbnailsAsync()
    {
        var scan = _thumbnailScan;
        try
        {
            await _thumbnailRetirement;
            if (_disposed || scan is null || !ReferenceEquals(scan, _thumbnailScan) ||
                _thumbnailActivity is not { IsActive: true }) return;
            foreach (var row in _rows)
                if (row.IsRealized) OnRecoveryThumbnailRequested(RecoveryGallery, row);
        }
        catch (Exception error) { if (!_disposed) PresentFailure(error); }
    }
}
