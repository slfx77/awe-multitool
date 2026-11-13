using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Lifetime;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.WinUI.Images;

namespace AweMultitool;

/// <summary>Adapts the retained Audio catalog to the existing shared artwork worker and source lifetime.</summary>
public sealed partial class AudioTab
{
    private ApplicationThumbnailCache? _thumbnailCache;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213",
        Justification = "RetireAudioThumbnails transfers the loader to _thumbnailInputs before clearing it; awaited cleanup retains failed owners for RetryAudioThumbnailInputsAsync.")]
    private ThumbnailLoader<AudioRef>? _thumbnails;
    private BrowserSnapshot? _thumbnailSnapshot;
    private Task _thumbnailRetirement = Task.CompletedTask;
    private readonly RetainedAsyncDisposal _thumbnailInputs = new();

    /// <summary>Borrows the window's existing bounded persistent artwork cache without opening storage.</summary>
    /// <param name="cache">The common per-application cache used by all applicable browsers.</param>
    /// <exception cref="ArgumentNullException">The cache is null.</exception>
    /// <exception cref="ObjectDisposedException">The pane has already retired.</exception>
    /// <exception cref="InvalidOperationException">A different cache was already assigned.</exception>
    public void ConfigureThumbnailCache(ApplicationThumbnailCache cache)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_thumbnailCache is not null && !ReferenceEquals(_thumbnailCache, cache))
            throw new InvalidOperationException("The Audio artwork cache has already been assigned.");
        _thumbnailCache = cache;
    }

    /// <summary>Queues only a current realized occurrence; language and layout changes retain the same worker.</summary>
    /// <param name="sender">The shared gallery requesting artwork.</param>
    /// <param name="tile">The retained audio tile, independent of playback focus and export checks.</param>
    private void OnAudioThumbnailRequested(object? sender, ThumbnailTile tile)
    {
        if (_disposed || tile is not AudioEntryRow item || !item.CanRequestThumbnail ||
            _thumbnailSnapshot is not { } snapshot || snapshot.CancellationToken.IsCancellationRequested ||
            !ReferenceEquals(item.ArtworkSnapshot, snapshot) ||
            !ReferenceEquals(snapshot, Workflow.Workspace.Session.Current)) return;
        try { (_thumbnails ?? CreateAudioThumbnailLoader(snapshot)).Request(item); }
        catch (Exception error)
        {
            if (!_disposed && !snapshot.CancellationToken.IsCancellationRequested)
                Workflow.Window.ReportFailure(nameof(AudioTab), error);
        }
    }

    /// <summary>Starts the shared bounded worker while retaining the catalog's exact source generation.</summary>
    /// <param name="snapshot">The catalog still displayed by this pane.</param>
    /// <returns>The new loader; older workers drain separately without blocking the UI thread.</returns>
    /// <exception cref="InvalidOperationException">The source retired before lease acquisition.</exception>
    private ThumbnailLoader<AudioRef> CreateAudioThumbnailLoader(BrowserSnapshot snapshot)
    {
        BrowserLease? lease = snapshot.AcquireLease();
        ThumbnailLoader<AudioRef>? loader = null;
        try
        {
            var scale = XamlRoot is { RasterizationScale: > 0 } root ? root.RasterizationScale : 1.0;
            var producer = new AudioArtworkProducer(snapshot.Source.Id, _thumbnailCache, Workflow.MediaDecoders);
            loader = new ThumbnailLoader<AudioRef>(DispatcherQueue,
                Math.Max(1, (int)Math.Round(ThumbnailGallery.ThumbnailCellDips * scale)), scale,
                inputOwner: lease);
            lease = null;
            loader.BeginContentSession(producer.Produce, snapshot.CancellationToken);
            _thumbnails = loader;
            return loader;
        }
        catch
        {
            IAsyncDisposable owner = loader is not null ? loader : lease!;
            BeginAudioThumbnailRetirement(_thumbnailInputs.Own(owner)!);
            throw;
        }
    }

    /// <summary>Detaches obsolete work immediately and retains every asynchronous retirement until window shutdown.</summary>
    /// <returns>The aggregate drain task shared with earlier source replacements.</returns>
    private ValueTask RetireAudioThumbnails()
    {
        var cleanup = _thumbnailInputs.Own(_thumbnails);
        _thumbnails = null;
        _thumbnailSnapshot = null;
        if (cleanup is not null) BeginAudioThumbnailRetirement(cleanup);
        return new ValueTask(_thumbnailRetirement);
    }

    /// <summary>Publishes the initial drain before callbacks can reenter source replacement or shutdown.</summary>
    /// <param name="cleanup">The Shared handle retaining the detached loader or untransferred source lease.</param>
    private void BeginAudioThumbnailRetirement(IAsyncDisposable cleanup)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _thumbnailRetirement = Task.WhenAll(_thumbnailRetirement, completion.Task);
        _ = CompleteAudioThumbnailRetirementAsync(cleanup, completion);
    }

    /// <summary>Observes initial cleanup while Shared retains unfinished owners for explicit retry.</summary>
    /// <param name="cleanup">The already registered owner, detached from current presentation.</param>
    /// <param name="completion">The marker already joined into the source-retirement barrier.</param>
    /// <returns>Completion after the original cleanup outcome has been published.</returns>
    private static async Task CompleteAudioThumbnailRetirementAsync(IAsyncDisposable cleanup, TaskCompletionSource completion)
    {
        try { await cleanup.DisposeAsync(); completion.SetResult(); }
        catch (Exception failure) { completion.SetException(failure); }
    }

    /// <summary>Retries detached inputs after their initial attempts settle, without touching the current loader.</summary>
    /// <returns>Completion after retained inputs retire; failed worker drains remain fail-closed in Shared.</returns>
    private async Task RetryAudioThumbnailInputsAsync()
    {
        Task retirement;
        do
        {
            retirement = _thumbnailRetirement;
            await retirement.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext |
                                            ConfigureAwaitOptions.SuppressThrowing);
            await _thumbnailInputs.RetryFailedAsync();
        } while (!ReferenceEquals(retirement, _thumbnailRetirement));
        _thumbnailRetirement = Task.CompletedTask;
    }
}
