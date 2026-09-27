using AweMultitool.Core.Formats.Images;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>
///     Produces the pixels behind a <see cref="CanvasRef" />, whatever holds them.
/// </summary>
/// <remarks>
///     <para>
///         Two stores exist. Generations 1 and 2 keep images as <c>Canv</c> chunks inside an <c>.omt</c>
///         container; generations 3 and 4 ship no container at all and every image is a loose file. Both
///         answer the same two questions, so every browse, preview, thumbnail, export and glTF path above
///         this line is written once.
///     </para>
///     <para>
///         <see cref="Encode(CanvasRef)" /> sits beside <see cref="Decode(CanvasRef)" /> rather than on top of it, so that a loose
///         PNG is never decoded and re-encoded on its way into a glTF. Neither is expressed in terms of the
///         other: each store takes its own cheapest route to each answer.
///     </para>
/// </remarks>
public interface ITextureSource
{
    /// <summary>Decodes one image to straight RGBA, top-left origin, exactly W*H*4 bytes.</summary>
    CanvasImage Decode(CanvasRef reference);

    /// <summary>Decodes the source occurrence with cancellation during its reader and pixel processing.</summary>
    /// <param name="reference">The original image occurrence.</param>
    /// <param name="cancellationToken">Cancels source reads, decoding and obsolete results.</param>
    /// <returns>Owned straight RGBA pixels in top-left order.</returns>
    CanvasImage Decode(CanvasRef reference, CancellationToken cancellationToken);

    /// <summary>Produces PNG bytes, re-encoding only when the store does not already hold one.</summary>
    EncodedTexture Encode(CanvasRef reference);

    /// <summary>Prepares PNG artwork with cancellation during source reads and supported image processing.</summary>
    /// <param name="reference">The original image occurrence.</param>
    /// <param name="cancellationToken">Cancels preparation without publishing an obsolete result.</param>
    /// <returns>Owned PNG bytes and measured image facts.</returns>
    EncodedTexture Encode(CanvasRef reference, CancellationToken cancellationToken);

    /// <summary>Whether this source can answer for <paramref name="reference" />.</summary>
    bool Owns(CanvasRef reference);
}
