using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Turns an image from any store into a texture the model pipeline can carry.</summary>
/// <remarks>
///     This is the seam between <see cref="ITextureSource" />, which knows how to get pixels, and
///     <see cref="LegacyModelDocument" />, which carries them. It lives on the mesh side so that
///     <c>Core.Formats.Canvas</c> keeps no dependency on <c>Core.Formats.Mesh</c> — today that edge runs
///     one way only, and it is worth keeping that way.
/// </remarks>
public static class CanvasTexture
{
    /// <summary>Decodes one <c>Canv</c> chunk to a PNG-backed <see cref="ModelTexture" />.</summary>
    public static ModelTexture Create(ReadOnlySpan<byte> container, ArchiveEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return Create(new BorrowedBinaryReader(container).Slice(entry.Offset, entry.Size), entry);
    }

    /// <summary>Decodes a borrowed canvas leaf and preserves its original model texture identity.</summary>
    /// <param name="payload">The already bounded readable, seekable leaf at the canvas signature.</param>
    /// <param name="entry">The original canvas occurrence supplying its name and chunk identifier.</param>
    /// <param name="cancellationToken">Cancels reading and decoding, with checks around PNG encoding.</param>
    /// <returns>An independently owned PNG-backed texture with the existing alpha classification.</returns>
    /// <remarks>The incoming stream position is restored and the stream remains open.</remarks>
    public static ModelTexture Create(Stream payload, ArchiveEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return From(OmtTextureSource.Encode(payload, entry.Name, cancellationToken), entry.Name, entry.Id);
    }

    /// <summary>Builds a model texture from a bounded borrowed leaf without copying its encoded bytes.</summary>
    /// <param name="payload">The canvas-only extent, independent of the entry's containing offset.</param>
    /// <param name="entry">The source occurrence used for the model texture label and chunk identity.</param>
    /// <returns>Owned pixels and the same model metadata as the streaming overload.</returns>
    internal static ModelTexture Create(BorrowedBinaryReader payload, ArchiveEntry entry) =>
        From(OmtTextureSource.Encode(payload, entry.Name), entry.Name, entry.Id);

    /// <summary>Wraps a source's encoded output as the texture the model pipeline carries.</summary>
    public static ModelTexture From(EncodedTexture encoded, string name, int sourceChunkId = -1)
    {
        ArgumentNullException.ThrowIfNull(encoded);
        return new ModelTexture
        {
            Name = name,
            PngBytes = encoded.Png,
            SourceChunkId = sourceChunkId,
            Width = encoded.Width,
            Height = encoded.Height,
            HasTransparency = encoded.HasTransparency,
            HasSoftAlpha = encoded.HasSoftAlpha
        };
    }
}
