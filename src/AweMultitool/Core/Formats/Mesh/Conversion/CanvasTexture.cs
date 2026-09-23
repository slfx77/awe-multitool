using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Turns an image from any store into a texture the model pipeline can carry.</summary>
/// <remarks>
///     This is the seam between <see cref="ITextureSource" />, which knows how to get pixels, and
///     <see cref="ModelDocument" />, which carries them. It lives on the mesh side so that
///     <c>Core.Formats.Canvas</c> keeps no dependency on <c>Core.Formats.Mesh</c> — today that edge runs
///     one way only, and it is worth keeping that way.
/// </remarks>
public static class CanvasTexture
{
    /// <summary>Decodes one <c>Canv</c> chunk to a PNG-backed <see cref="ModelTexture" />.</summary>
    public static ModelTexture Create(ReadOnlySpan<byte> container, ArchiveEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return From(
            OmtTextureSource.Encode(container.Slice((int)entry.Offset, (int)entry.Size), entry.Name),
            entry.Name,
            entry.Id);
    }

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