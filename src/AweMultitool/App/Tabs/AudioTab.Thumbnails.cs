using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.WinUI.Images;

namespace AweMultitool;

/// <summary>Adapts the retained Audio catalog to the existing shared artwork worker and source lifetime.</summary>
public sealed partial class AudioTab
{
    private ApplicationThumbnailCache? _thumbnailCache;
    private ThumbnailLoader<AudioRef>? _thumbnails;
    private BrowserLease? _thumbnailLease;
    private BrowserSnapshot? _thumbnailSnapshot;
    private Task _thumbnailRetirement = Task.CompletedTask;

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
        var lease = snapshot.AcquireLease();
        ThumbnailLoader<AudioRef>? loader = null;
        try
        {
            var scale = XamlRoot is { RasterizationScale: > 0 } root ? root.RasterizationScale : 1.0;
            var producer = new AudioArtworkProducer(snapshot.Source.Id, _thumbnailCache);
            loader = new ThumbnailLoader<AudioRef>(DispatcherQueue,
                Math.Max(1, (int)Math.Round(ThumbnailGallery.ThumbnailCellDips * scale)), scale);
            loader.BeginContentSession(producer.Produce, snapshot.CancellationToken);
            _thumbnailLease = lease;
            _thumbnails = loader;
            return loader;
        }
        catch
        {
            _thumbnailRetirement = Task.WhenAll(_thumbnailRetirement, ReleaseAudioThumbnailOwnerAsync(loader, lease));
            throw;
        }
    }

    /// <summary>Detaches obsolete work immediately and retains every asynchronous retirement until window shutdown.</summary>
    /// <returns>The aggregate drain task shared with earlier source replacements.</returns>
    private ValueTask RetireAudioThumbnails()
    {
        var loader = _thumbnails;
        var lease = _thumbnailLease;
        _thumbnails = null;
        _thumbnailLease = null;
        _thumbnailSnapshot = null;
        if (loader is not null || lease is not null)
            _thumbnailRetirement = Task.WhenAll(_thumbnailRetirement, ReleaseAudioThumbnailOwnerAsync(loader, lease));
        return new ValueTask(_thumbnailRetirement);
    }

    /// <summary>Drains file preparation, native artwork and cache access before releasing source ownership.</summary>
    /// <param name="loader">The detached worker, or null after incomplete construction.</param>
    /// <param name="lease">The source lease retained until all worker requests finish.</param>
    /// <returns>Complete retirement, preserving independent cleanup failures.</returns>
    private static async Task ReleaseAudioThumbnailOwnerAsync(ThumbnailLoader<AudioRef>? loader, BrowserLease? lease)
    {
        Exception? failure = null;
        try { if (loader is not null) await loader.DisposeAsync().ConfigureAwait(false); }
        catch (Exception error) { failure = error; }
        try { if (lease is not null) await lease.DisposeAsync().ConfigureAwait(false); }
        catch (Exception error)
        {
            failure = failure is null ? error : new AggregateException(
                "Audio artwork worker and source cleanup both failed.", failure, error);
        }
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
