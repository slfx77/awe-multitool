using Microsoft.UI.Dispatching;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.WinUI.Images;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool;

/// <summary>Retains one catalog's thumbnail decoder and source until all queued and native work drains.</summary>
internal sealed class ModelThumbnailSession : IAsyncDisposable
{
    private readonly ThumbnailLoader<ModelPreviewRequest> _loader;
    private readonly ModelThumbnailSource _source;
    private readonly BrowserLease? _lease;
    private Task? _disposal;

    /// <summary>Creates an independent bounded decoder context on the gallery's owning UI thread.</summary>
    /// <param name="dispatcher">The gallery dispatcher, never awaited by a decoder.</param>
    /// <param name="scale">Current display rasterization scale.</param>
    /// <param name="root">The installed game or direct model directory.</param>
    /// <param name="cache">The application's optional shared artwork cache.</param>
    /// <param name="lease">An already acquired catalog lease whose ownership transfers on success.</param>
    /// <param name="cancellationToken">The catalog lifetime; retirement also cancels direct-file sessions.</param>
    internal ModelThumbnailSession(DispatcherQueue dispatcher, double scale, string root,
        ApplicationThumbnailCache? cache, BrowserLease? lease, CancellationToken cancellationToken)
    {
        _source = new ModelThumbnailSource(root, cache, lease?.Snapshot);
        _loader = new ThumbnailLoader<ModelPreviewRequest>(dispatcher,
            (int)Math.Round(ThumbnailGallery.ThumbnailCellDips * scale), scale);
        _loader.BeginContentSession(_source.Produce, cancellationToken);
        _lease = lease;
    }

    /// <summary>Queues only the gallery's currently realized model tile through its existing bounded worker.</summary>
    /// <param name="tile">The exact immutable preparation request and retained row identity.</param>
    internal void Request(ModelThumbnailTile tile)
    {
        if (_disposal is null && tile.CanRequestThumbnail) _loader.Request(tile);
    }

    /// <summary>Publishes retirement before cancellation callbacks can reenter the owner.</summary>
    /// <returns>The same complete worker, native and source retirement on every invocation.</returns>
    public ValueTask DisposeAsync()
    {
        if (_disposal is not null) return new ValueTask(_disposal);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _disposal = completion.Task;
        _ = RetireAsync(completion);
        return new ValueTask(_disposal);
    }

    /// <summary>Drains decoding and GPU reads before releasing the catalog, retaining every cleanup failure.</summary>
    /// <param name="completion">The already published retirement marker.</param>
    /// <returns>Completion of cleanup and transfer of its full error state.</returns>
    private async Task RetireAsync(TaskCompletionSource completion)
    {
        List<Exception> failures = [];
        try { await _loader.DisposeAsync(); }
        catch (Exception failure) { failures.Add(failure); }
        try { await _source.DisposeAsync(); }
        catch (Exception failure) { failures.Add(failure); }
        // An uncertain native retirement retains its own capture lease; this session lease still
        // protects preparation until the loader has finished and all release attempts are observed.
        try { if (_lease is not null) await _lease.DisposeAsync(); }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count == 0) completion.TrySetResult();
        else completion.TrySetException(new AggregateException("Model thumbnail retirement failed.", failures));
    }
}
