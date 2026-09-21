using AweMultitool.Core.Formats.Images;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>Serves mixed image references while retaining at most one container handle.</summary>
/// <remarks>Calls are serialized by the owner; each worker requires its own cache. Disposal releases its retained source.</remarks>
public sealed class TextureSourceCache : ITextureSource, IDisposable, IAsyncDisposable
{
    private OmtTextureSource? _container;
    private Task? _retirement;
    private bool _disposed;

    /// <summary>Reports whether this live cache can resolve the supplied reference.</summary>
    /// <param name="reference">A loose image or container occurrence.</param>
    /// <returns>True while the cache has not been disposed.</returns>
    public bool Owns(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return !_disposed;
    }

    /// <summary>Decodes through the source selected by the occurrence.</summary>
    /// <param name="reference">The image to decode.</param>
    /// <returns>The decoded straight RGBA image.</returns>
    public CanvasImage Decode(CanvasRef reference) => Decode(reference, CancellationToken.None);

    /// <summary>Decodes a container occurrence with cancellable bounded reads, or a loose image.</summary>
    /// <param name="reference">The image to decode.</param>
    /// <param name="cancellationToken">Cancels container decoding and checks cancellation around loose decoding.</param>
    /// <returns>The decoded straight RGBA image.</returns>
    public CanvasImage Decode(CanvasRef reference, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = SourceFor(reference);
        var image = source is OmtTextureSource container
            ? container.Decode(reference, cancellationToken)
            : source.Decode(reference);
        cancellationToken.ThrowIfCancellationRequested();
        return image;
    }

    /// <summary>Encodes the selected image while preserving already encoded loose PNGs.</summary>
    /// <param name="reference">The image to encode.</param>
    /// <returns>PNG bytes and image facts.</returns>
    public EncodedTexture Encode(CanvasRef reference) => Encode(reference, CancellationToken.None);

    /// <summary>Encodes with cancellation during supported decoding and around PNG preparation.</summary>
    /// <param name="reference">The image to encode.</param>
    /// <param name="cancellationToken">Cancels source decoding and checks cancellation around encoding.</param>
    /// <returns>PNG bytes and image facts.</returns>
    public EncodedTexture Encode(CanvasRef reference, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = SourceFor(reference);
        var encoded = source is OmtTextureSource container
            ? container.Encode(reference, cancellationToken)
            : source.Encode(reference);
        cancellationToken.ThrowIfCancellationRequested();
        return encoded;
    }

    /// <summary>Retires the currently held container and rejects subsequent image operations.</summary>
    /// <remarks>Any admitted source work drains asynchronously; <see cref="DisposeAsync"/> awaits the same retirement.</remarks>
    public void Dispose() => _ = Retire();

    /// <summary>Rejects subsequent operations and waits for the retained source's admitted reads to finish.</summary>
    /// <returns>The same source retirement on repeated calls, including after synchronous disposal.</returns>
    public ValueTask DisposeAsync() => new(Retire());

    /// <summary>Captures source retirement once so an asynchronous owner can await prior synchronous disposal.</summary>
    /// <returns>Completion of source handle release, or an already completed task for an empty cache.</returns>
    private Task Retire()
    {
        if (_retirement is not null)
            return _retirement;
        _disposed = true;
        var container = _container;
        _container = null;
        _retirement = container?.DisposeAsync().AsTask() ?? Task.CompletedTask;
        return _retirement;
    }

    /// <summary>Selects loose decoding or replaces the retained container before opening another.</summary>
    /// <param name="reference">The occurrence that determines the backing store.</param>
    /// <returns>The matching source.</returns>
    private ITextureSource SourceFor(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (reference.Origin == CanvasOrigin.LooseFile)
            return LooseTextureSource.Instance;

        if (_container?.Owns(reference) != true)
        {
            _container?.Dispose();
            _container = null;
            _container = OmtTextureSource.Open(reference.SourcePath);
        }
        return _container;
    }
}
