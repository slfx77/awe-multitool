namespace AweMultitool.Core.Formats.Canvas;

/// <summary>Owns a prepared texture source and the occurrence metadata read from that same source.</summary>
/// <remarks>Use with the shared owned-preparation lifecycle so superseded results release their retained input.</remarks>
internal sealed class TextureSourcePreparation : IAsyncDisposable
{
    /// <summary>Takes ownership of the source after its metadata has been prepared successfully.</summary>
    /// <param name="source">The retained container or stateless loose-file source.</param>
    /// <param name="items">Live entries followed by optional nonduplicate recovered entries.</param>
    private TextureSourcePreparation(ITextureSource source, IReadOnlyList<CanvasRef> items)
    {
        Source = source;
        Items = items;
    }

    /// <summary>The source retained for previews and thumbnails using these occurrences.</summary>
    public ITextureSource Source { get; }

    /// <summary>Occurrences in original catalog and recovery order; presentation may sort them separately.</summary>
    public IReadOnlyList<CanvasRef> Items { get; }

    /// <summary>Opens one source and reads matching metadata without retaining whole-container bytes.</summary>
    /// <param name="source">The selected source; scanned OMT offsets are refreshed from the newly opened handle.</param>
    /// <param name="includeRecovered">Whether to append recovered canvases that do not duplicate live chunks.</param>
    /// <param name="cancellationToken">Cancels metadata and recovery work; partial source ownership is released on failure.</param>
    /// <returns>An owning result whose source must be retired when its consumers finish.</returns>
    /// <remarks>Malformed or inaccessible recovery data leaves live entries available. Other failures and cancellation propagate.</remarks>
    public static TextureSourcePreparation Read(CanvasSource source, bool includeRecovered,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var opened = source.Open();
        try
        {
            IReadOnlyList<CanvasRef> items = source.Live;
            if (opened is OmtTextureSource omt)
            {
                var live = omt.ReadLive(cancellationToken);
                items = live;
                if (includeRecovered)
                {
                    try
                    {
                        var all = new List<CanvasRef>(live);
                        foreach (var recovered in omt.Recover(cancellationToken))
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (!recovered.IsDuplicateOfLiveChunk) all.Add(recovered);
                        }
                        items = all;
                    }
                    catch (Exception ex) when (ex is InvalidDataException or IOException)
                    {
                        // A recovery failure does not invalidate entries read from the live directory.
                    }
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            return new TextureSourcePreparation(opened, items);
        }
        catch
        {
            if (opened is IDisposable disposable) disposable.Dispose();
            throw;
        }
    }

    /// <summary>Retires an owned container and waits for admitted reads; loose-file singleton disposal is a no-op.</summary>
    /// <returns>The completion of retained source release.</returns>
    public ValueTask DisposeAsync() => Source is OmtTextureSource omt ? omt.DisposeAsync() : ValueTask.CompletedTask;
}
