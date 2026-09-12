namespace AweMultitool.Core.Formats.Canvas;

/// <summary>
///     Scales a decoded canvas to fit a square cell, for a gallery of many images.
/// </summary>
/// <remarks>
///     Two rules, each chosen for what this game actually ships. Small images scale up by a whole number
///     only, because 63 canvases are 8x8 and every glyph of the bitmap font is 8, 16 or 32 pixels square —
///     pixel art that any fractional or filtered scale turns to mush. Large images average down with the
///     alpha as a weight, because <see cref="OmCvDecoder" /> leaves the key colour in RGB where it zeroes
///     alpha, so an unweighted average drags that colour into the visible edge and haloes every sprite.
/// </remarks>
public static class CanvasThumbnailer
{
    /// <summary>Scales <paramref name="image" /> to fit a <paramref name="cellPixels" /> square.</summary>
    public static CanvasImage Fit(CanvasImage image, int cellPixels)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cellPixels);

        var longest = Math.Max(image.Width, image.Height);
        if (longest == cellPixels)
        {
            return image;
        }

        if (longest < cellPixels)
        {
            var factor = cellPixels / longest;
            return factor <= 1 ? image : UpscaleNearest(image, factor);
        }

        var scale = (double)cellPixels / longest;
        var width = Math.Max(1, (int)Math.Round(image.Width * scale));
        var height = Math.Max(1, (int)Math.Round(image.Height * scale));
        return DownscaleBox(image, width, height);
    }

    /// <summary>Replicates each pixel <paramref name="factor" /> times in both directions.</summary>
    private static CanvasImage UpscaleNearest(CanvasImage image, int factor)
    {
        var width = image.Width * factor;
        var height = image.Height * factor;
        var output = new byte[width * height * 4];

        for (var y = 0; y < height; y++)
        {
            var sourceRow = y / factor * image.Width * 4;
            var targetRow = y * width * 4;

            for (var x = 0; x < width; x++)
            {
                var source = sourceRow + x / factor * 4;
                var target = targetRow + x * 4;
                output[target] = image.Rgba[source];
                output[target + 1] = image.Rgba[source + 1];
                output[target + 2] = image.Rgba[source + 2];
                output[target + 3] = image.Rgba[source + 3];
            }
        }

        return new CanvasImage(width, height, image.Depth, output);
    }

    /// <summary>Averages each destination pixel over its source box, weighting colour by alpha.</summary>
    private static CanvasImage DownscaleBox(CanvasImage image, int width, int height)
    {
        var output = new byte[width * height * 4];

        for (var y = 0; y < height; y++)
        {
            var sourceTop = y * image.Height / height;
            var sourceBottom = Math.Max(sourceTop + 1, (y + 1) * image.Height / height);

            for (var x = 0; x < width; x++)
            {
                var sourceLeft = x * image.Width / width;
                var sourceRight = Math.Max(sourceLeft + 1, (x + 1) * image.Width / width);

                Accumulate(
                    image, sourceLeft, sourceTop, sourceRight, sourceBottom,
                    out var red, out var green, out var blue, out var alpha, out var count);

                var target = (y * width + x) * 4;

                // Dividing colour by the alpha total rather than the pixel count is what keeps a
                // fully transparent neighbour from voting for its key colour.
                output[target] = alpha > 0 ? (byte)(red / alpha) : (byte)0;
                output[target + 1] = alpha > 0 ? (byte)(green / alpha) : (byte)0;
                output[target + 2] = alpha > 0 ? (byte)(blue / alpha) : (byte)0;
                output[target + 3] = (byte)(alpha / count);
            }
        }

        return new CanvasImage(width, height, image.Depth, output);
    }

    private static void Accumulate(
        CanvasImage image, int left, int top, int right, int bottom,
        out long red, out long green, out long blue, out long alpha, out int count)
    {
        red = green = blue = alpha = 0;
        count = 0;

        for (var y = top; y < bottom; y++)
        {
            var row = y * image.Width * 4;
            for (var x = left; x < right; x++)
            {
                var source = row + x * 4;
                var a = image.Rgba[source + 3];

                red += image.Rgba[source] * a;
                green += image.Rgba[source + 1] * a;
                blue += image.Rgba[source + 2] * a;
                alpha += a;
                count++;
            }
        }
    }
}