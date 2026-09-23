using AweMultitool.Core.Formats.Images;
using Slfx77.Multitool.Core.Lifetime;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>Serves mixed image references while retaining at most one container handle.</summary>
/// <remarks>Calls are serialized by the owner; each worker requires its own cache. Disposal releases its retained source.</remarks>
public sealed class TextureSourceCache : ITextureSource, IDisposable, IAsyncDisposable
{
    private readonly SequentialResourceOwner<string, OmtTextureSource> _sources =
        new(OmtTextureSource.Open, StringComparer.OrdinalIgnoreCase);

    /// <summary>Reports whether this live cache can resolve the supplied reference.</summary>
    /// <param name="reference">A loose image or container occurrence.</param>
    /// <returns>True while the cache has not been disposed.</returns>
    public bool Owns(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return !_sources.IsDisposed;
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
    public void Dispose() => _sources.Dispose();

    /// <summary>Rejects subsequent operations and waits for the retained source's admitted reads to finish.</summary>
    /// <returns>The same source retirement on repeated calls, including after synchronous disposal.</returns>
    public ValueTask DisposeAsync() => _sources.DisposeAsync();

    /// <summary>Selects loose decoding or replaces the retained container before opening another.</summary>
    /// <param name="reference">The occurrence that determines the backing store.</param>
    /// <returns>The matching source.</returns>
    private ITextureSource SourceFor(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ObjectDisposedException.ThrowIf(_sources.IsDisposed, this);
        if (reference.Origin == CanvasOrigin.LooseFile)
            return LooseTextureSource.Instance;

        return _sources.GetOrOpen(reference.SourcePath);
    }
}
