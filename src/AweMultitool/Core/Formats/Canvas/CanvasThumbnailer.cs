using System.Runtime.InteropServices;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>Adapts decoded game canvases to the shared pixel-art thumbnail fitting policy.</summary>
/// <remarks>Game depth remains application metadata; Shared owns integer enlargement and alpha-weighted reduction.</remarks>
public static class CanvasThumbnailer
{
    /// <summary>Fits a canvas using the shared gallery policy, retaining its source depth and unchanged-image identity.</summary>
    /// <param name="image">The decoded canvas, retained without mutating its pixels.</param>
    /// <param name="cellPixels">The positive square cell edge in device pixels.</param>
    /// <returns>The original canvas if no resizing is needed; otherwise an owned fitted canvas.</returns>
    public static CanvasImage Fit(CanvasImage image, int cellPixels) =>
        Fit(image, cellPixels, CancellationToken.None);

    /// <summary>Fits a canvas while allowing retired gallery preparation to cancel during pixel processing.</summary>
    /// <param name="image">The decoded canvas and unchanged source depth.</param>
    /// <param name="cellPixels">The positive square cell edge in device pixels.</param>
    /// <param name="cancellationToken">Cancels fitting before partial pixels can be returned.</param>
    /// <returns>The original canvas for a no-op, or the fitted shared buffer with the original depth.</returns>
    /// <exception cref="ArgumentNullException">The canvas is null.</exception>
    /// <exception cref="ArgumentException">The dimensions or buffer are invalid.</exception>
    /// <exception cref="OverflowException">The fitted image exceeds managed buffer limits.</exception>
    /// <exception cref="OperationCanceledException">Thumbnail preparation is canceled.</exception>
    public static CanvasImage Fit(CanvasImage image, int cellPixels, CancellationToken cancellationToken)
    {
        var fitted = FitDecoded(image, cellPixels, cancellationToken);
        if (fitted.Width == image.Width && fitted.Height == image.Height) return image;
        // Shared's fitted result owns one complete array. Retain it rather than allocating a second pixel buffer.
        var pixels = MemoryMarshal.TryGetArray(fitted.Pixels, out var buffer) &&
                     buffer.Offset == 0 && buffer.Count == buffer.Array!.Length
            ? buffer.Array! : fitted.Pixels.ToArray();
        return new CanvasImage(fitted.Width, fitted.Height, image.Depth, pixels);
    }

    /// <summary>Returns shared normalized pixels directly for gallery workers without allocating a second pixel buffer.</summary>
    /// <param name="image">The source canvas whose decoder owns the input pixels.</param>
    /// <param name="cellPixels">The requested positive square thumbnail edge.</param>
    /// <param name="cancellationToken">Cancels pixel fitting and prevents partial publication.</param>
    /// <returns>Borrowed original pixels for no resizing, otherwise one owned fitted RGBA buffer.</returns>
    internal static DecodedImage FitDecoded(CanvasImage image, int cellPixels, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        return ImageThumbnailFitter.Fit(new DecodedImage(image.Width, image.Height, image.Rgba),
            cellPixels, cancellationToken);
    }
}
