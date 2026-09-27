using AweMultitool.Core.Formats.Images;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>
///     Serves loose image files, sniffing the format rather than trusting the extension.
/// </summary>
/// <remarks>
///     Stateless, and deliberately so: generations 3 and 4 have no container, their listings run to
///     thousands of entries, and holding any of them would mean holding all of them.
/// </remarks>
public sealed class LooseTextureSource : ITextureSource
{
    private LooseTextureSource()
    {
    }

    /// <summary>The one instance; it has no state to keep apart.</summary>
    public static LooseTextureSource Instance { get; } = new();

    public bool Owns(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return reference.Origin == CanvasOrigin.LooseFile;
    }

    /// <summary>Decodes one original loose image without a cancelable request.</summary>
    /// <param name="reference">The loose image occurrence.</param>
    /// <returns>Full-resolution first-frame or DDS top-mip pixels.</returns>
    public CanvasImage Decode(CanvasRef reference) => Decode(reference, CancellationToken.None);

    /// <summary>Decodes through shared ordinary-image processing or AWE's DDS adapter with cancellation.</summary>
    /// <param name="reference">The loose image occurrence.</param>
    /// <param name="cancellationToken">Cancels source opening, decoding and pixel processing.</param>
    /// <returns>Independently owned full-resolution RGBA pixels.</returns>
    public CanvasImage Decode(CanvasRef reference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return LooseImageFile.Decode(reference.SourcePath, cancellationToken);
    }

    /// <summary>Prepares model artwork, preserving the original bytes of PNG input.</summary>
    /// <param name="reference">The original loose-image occurrence.</param>
    /// <returns>PNG artwork and measured alpha facts.</returns>
    public EncodedTexture Encode(CanvasRef reference) => Encode(reference, CancellationToken.None);

    /// <summary>Prepares artwork through shared PNG processing with cancellable loose-file reads.</summary>
    /// <param name="reference">The original loose-image occurrence.</param>
    /// <param name="cancellationToken">Cancels reads, decoding, PNG normalization and alpha analysis.</param>
    /// <returns>PNG artwork with full dimensions and measured alpha facts.</returns>
    public EncodedTexture Encode(CanvasRef reference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return LooseImageFile.Encode(reference.SourcePath, null, cancellationToken);
    }
}
