using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Tests.Core.Formats.Canvas;

/// <summary>
///     Gates for gallery scaling. These run without the corpus: the behaviour under test is arithmetic,
///     and the cases that matter are easier to state as fixtures than to find in the game.
/// </summary>
public sealed class CanvasThumbnailerTests
{
    /// <summary>
    ///     A tiny canvas must scale by a whole number. Every glyph of the bitmap font is 8, 16 or 32
    ///     pixels square, and a fractional scale is what turns them into mush.
    /// </summary>
    [Theory]
    [InlineData(8, 96, 96)]
    [InlineData(16, 96, 96)]
    [InlineData(32, 96, 96)]
    [InlineData(64, 96, 64)] // 96/64 is 1 after integer division, so it is left alone
    public void SmallSquaresScaleByAWholeNumber(int size, int cell, int expected)
    {
        var image = Solid(size, size, 10, 20, 30, 255);
        var fitted = CanvasThumbnailer.Fit(image, cell);

        Assert.Equal(expected, fitted.Width);
        Assert.Equal(expected, fitted.Height);
        Assert.Equal(fitted.Width * fitted.Height * 4, fitted.Rgba.Length);
    }

    [Fact]
    public void DownscalingKeepsAspectRatio()
    {
        // 256x29 is the game's HUD strip, the shape most likely to be squashed by a naive fit.
        var fitted = CanvasThumbnailer.Fit(Solid(256, 29, 200, 100, 50, 255), 96);

        Assert.Equal(96, fitted.Width);
        Assert.Equal(11, fitted.Height);
        Assert.Equal(96 * 11 * 4, fitted.Rgba.Length);
    }

    [Fact]
    public void ExactFitIsReturnedUnchanged()
    {
        var image = Solid(96, 96, 1, 2, 3, 255);
        Assert.Same(image, CanvasThumbnailer.Fit(image, 96));
    }

    /// <summary>
    ///     The decoder leaves the key colour in RGB where it zeroes alpha, so an unweighted average would
    ///     pull that colour into the visible edge. Here the transparent half is bright magenta and the
    ///     opaque half is black: every surviving pixel must stay black.
    /// </summary>
    [Fact]
    public void TransparentKeyColourDoesNotBleedIntoVisiblePixels()
    {
        const int size = 64;
        var rgba = new byte[size * size * 4];

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var i = (y * size + x) * 4;
                var transparent = x < size / 2;

                rgba[i] = transparent ? (byte)0xFF : (byte)0x00; // magenta key vs black
                rgba[i + 1] = 0x00;
                rgba[i + 2] = transparent ? (byte)0xFF : (byte)0x00;
                rgba[i + 3] = transparent ? (byte)0x00 : (byte)0xFF;
            }
        }

        var fitted = CanvasThumbnailer.Fit(new CanvasImage(size, size, 16, rgba), 16);

        for (var i = 0; i < fitted.Rgba.Length; i += 4)
        {
            if (fitted.Rgba[i + 3] == 0)
            {
                continue;
            }

            Assert.Equal(0, fitted.Rgba[i]);
            Assert.Equal(0, fitted.Rgba[i + 2]);
        }
    }

    [Fact]
    public void FullyTransparentInputStaysTransparent()
    {
        var fitted = CanvasThumbnailer.Fit(Solid(64, 64, 0xFF, 0x00, 0xFF, 0), 16);

        for (var i = 3; i < fitted.Rgba.Length; i += 4)
        {
            Assert.Equal(0, fitted.Rgba[i]);
        }
    }

    private static CanvasImage Solid(int width, int height, byte r, byte g, byte b, byte a)
    {
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = r;
            rgba[i + 1] = g;
            rgba[i + 2] = b;
            rgba[i + 3] = a;
        }

        return new CanvasImage(width, height, 32, rgba);
    }
}