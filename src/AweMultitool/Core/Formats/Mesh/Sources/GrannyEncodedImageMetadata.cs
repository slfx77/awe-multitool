// SPDX-License-Identifier: 0BSD
using System.Globalization;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Reports encoded Granny companion header facts without decoding pixels or inferring material opacity.</summary>
/// <param name="Container">The content-identified container, or an explicit unknown source category.</param>
/// <param name="Descriptor">Header-only declarations; alpha interpretation remains unknown.</param>
/// <param name="Issue">Why a header could not be interpreted, without discarding its original bytes.</param>
internal sealed record GrannyEncodedImageMetadata(string Container, SceneTextureDescriptor Descriptor, string? Issue)
{
    /// <summary>Identifies original loose bytes rather than treating a filename extension as proof of a format.</summary>
    /// <param name="bytes">The exact retained source bytes, including potentially malformed image content.</param>
    /// <param name="name">The original source path used only in header error descriptions.</param>
    /// <returns>First-image declared metadata, without validating later images; or unknown fields with a reason while leaving the bytes retainable.</returns>
    internal static GrannyEncodedImageMetadata Loose(byte[] bytes, string name)
    {
        var container = "unknown";
        if (DdsFile.IsDds(bytes)) container = "dds";
        else if (ImageWriter.IsPng(bytes)) container = "png";
        try
        {
            if (container == "dds")
            {
                var info = DdsFile.ReadInfo(bytes, name);
                return new(container, new SceneTextureDescriptor(info.Width, info.Height,
                    bitsPerPixel: info.Depth > 0 ? info.Depth : null,
                    layout: "Original DDS header and complete encoded payload; material alpha remains unprepared."), null);
            }
            using var source = new MemoryStream(bytes, writable: false);
            var identified = ImageFrameDecoder.IdentifyHeader(source);
            var format = identified.Format;
            if (!string.IsNullOrWhiteSpace(format)) container = format.ToLowerInvariant();
            return new(container, new SceneTextureDescriptor(identified.Width, identified.Height,
                bitsPerPixel: identified.BitsPerPixel > 0 ? identified.BitsPerPixel : null,
                layout: "Original encoded image; pixel readability and material alpha remain unprepared."), null);
        }
        catch (Exception error) when (LooseImageFile.IsDecodeFailure(error))
        {
            return new(container, new SceneTextureDescriptor(),
                $"Image header could not be interpreted: {error.Message}");
        }
    }

    /// <summary>Describes a complete sibling canvas chunk using only the existing catalog's parsed header.</summary>
    /// <param name="bytes">The full encoded canvas payload, never an extracted pixel body.</param>
    /// <param name="info">Metadata from the existing header-only canvas reader, or null when malformed.</param>
    /// <returns>Known source storage declarations while keeping alpha meaning unknown even when a mechanism is declared.</returns>
    internal static GrannyEncodedImageMetadata Canvas(ReadOnlySpan<byte> bytes, CanvasInfo? info)
    {
        var container = "omt.canvas";
        if (bytes.StartsWith("OmCv"u8)) container = "OmCv";
        else if (bytes.StartsWith("OmMC"u8)) container = "OmMC";
        if (info is null)
            return new(container, new SceneTextureDescriptor(), "Canvas header could not be interpreted; full original payload retained.");
        var storage = info.Omt;
        return new(container, new SceneTextureDescriptor(
            width: info.Width > 0 ? info.Width : null, height: info.Height > 0 ? info.Height : null,
            bitsPerPixel: info.Depth > 0 ? info.Depth : null,
            pixelFormatNamespace: "OMT canvas depth", pixelFormatCode: info.Depth.ToString(CultureInfo.InvariantCulture),
            layout: string.Create(CultureInfo.InvariantCulture,
                $"revision={storage?.Version}; rowBytes={storage?.RowBytes}; packUnitBytes={storage?.PackUnitSize}; palette={storage?.PaletteKind}; paletteEntries={storage?.PaletteEntries}; declaredTransparency={info.Transparency}; material alpha remains unprepared")), null);
    }
}
