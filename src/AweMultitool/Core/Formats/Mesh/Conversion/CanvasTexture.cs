using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Turns an OMT canvas chunk into a texture the model pipeline can carry.</summary>
public static class CanvasTexture
{
    /// <summary>Decodes one <c>Canv</c> chunk to a PNG-backed <see cref="ModelTexture"/>.</summary>
    public static ModelTexture Create(ReadOnlySpan<byte> container, ArchiveEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var image = OmCvDecoder.Decode(container.Slice((int)entry.Offset, (int)entry.Size), entry.Name);
        return new ModelTexture
        {
            Name = entry.Name,
            PngBytes = ImageWriter.WritePngToMemory(image.Width, image.Height, image.Rgba),
            SourceChunkId = entry.Id,
            Width = image.Width,
            Height = image.Height,
            HasTransparency = HasTransparentPixel(image.Rgba),
        };
    }

    /// <summary>
    /// Whether the decoded image contains a fully transparent pixel.
    /// </summary>
    /// <remarks>
    /// Canvases carry a colour key rather than an alpha channel, so the decoder emits either 0 or 255
    /// and there is no gradient to threshold. This is what tells a material it needs alpha testing.
    /// </remarks>
    private static bool HasTransparentPixel(ReadOnlySpan<byte> rgba)
    {
        for (var i = 3; i < rgba.Length; i += 4)
        {
            if (rgba[i] == 0)
            {
                return true;
            }
        }

        return false;
    }
}
