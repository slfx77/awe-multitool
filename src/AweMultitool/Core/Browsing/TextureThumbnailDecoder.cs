// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Browsing;

/// <summary>Adapts AWE DDS interpretation to the shared bounded ordinary-image thumbnail decoder.</summary>
internal static class TextureThumbnailDecoder
{
    /// <summary>The maximum source area admitted before allocating decoded pixels.</summary>
    internal const int MaximumSourcePixels = 16 * 1024 * 1024;
    /// <summary>The maximum source width or height admitted for thumbnail work.</summary>
    internal const int MaximumSourceEdge = 8192;

    /// <summary>Checks source dimensions without decoding pixels or retaining the borrowed stream.</summary>
    /// <param name="input">A readable, seekable input positioned at its image header.</param>
    /// <param name="name">The source label used only in DDS diagnostics.</param>
    /// <param name="token">Cancels metadata reads and admission.</param>
    /// <returns>Whether the identified image fits the source area and edge budgets.</returns>
    /// <remarks>The incoming position is restored on success and failure; malformed images retain their decoder errors.</remarks>
    internal static bool Fits(Stream input, string name, CancellationToken token)
    {
        var origin = input.Position;
        try
        {
            token.ThrowIfCancellationRequested();
            Span<byte> header = stackalloc byte[128];
            var count = input.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            token.ThrowIfCancellationRequested();
            input.Position = origin;
            if (!DdsFile.IsDds(header[..count]))
                return ImageThumbnailDecoder.Fits(input, MaximumSourcePixels, MaximumSourceEdge, token);
            var info = DdsFile.ReadInfo(header[..count], name);
            return ImageThumbnailDecoder.FitsDimensions(info.Width, info.Height, MaximumSourcePixels, MaximumSourceEdge);
        }
        finally { input.Position = origin; }
    }

    /// <summary>Decodes one admitted top mip or ordinary first frame without staging the encoded file.</summary>
    /// <param name="input">The caller-owned seekable image input.</param>
    /// <param name="name">The source label used only in DDS diagnostics.</param>
    /// <param name="token">Cancels source reads, DDS rows and shared ordinary-image decoding.</param>
    /// <returns>Independent straight-alpha RGBA pixels.</returns>
    /// <exception cref="NotSupportedException">The source dimensions exceed the thumbnail budget.</exception>
    /// <remarks>The stream remains open and its incoming position is restored.</remarks>
    internal static DecodedImage Decode(Stream input, string name, CancellationToken token)
    {
        var origin = input.Position;
        try
        {
            token.ThrowIfCancellationRequested();
            Span<byte> magic = stackalloc byte[4];
            var count = input.ReadAtLeast(magic, magic.Length, throwOnEndOfStream: false);
            token.ThrowIfCancellationRequested();
            input.Position = origin;
            if (!DdsFile.IsDds(magic[..count]))
                return ImageThumbnailDecoder.Decode(input, MaximumSourcePixels, MaximumSourceEdge, token);
            if (!Fits(input, name, token))
                throw new NotSupportedException("The image exceeds the thumbnail source dimensions.");
            return FromCanvas(DdsFile.Parse(input, name, token));
        }
        finally { input.Position = origin; }
    }

    /// <summary>Transfers an independently owned application pixel buffer into the shared representation without copying it.</summary>
    /// <param name="canvas">The decoded top-left RGBA canvas whose pixels remain unchanged after transfer.</param>
    /// <returns>The shared image borrowing the transferred managed pixel array.</returns>
    internal static DecodedImage FromCanvas(CanvasImage canvas) => new(canvas.Width, canvas.Height, canvas.Rgba);
}
