// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Formats.Audio;
using SixLabors.ImageSharp;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Exercises bounded first-frame image decoding through the registered archive preview operation.</summary>
public sealed class ArchiveImagePreviewTests
{
    /// <summary>Static previews use the first GIF frame even when a later frame cannot be decoded.</summary>
    /// <param name="malformedLaterFrame">Whether the second frame declares an invalid zero width.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnimatedImageUsesFirstFrameRegardlessOfPreparedSuffix(bool malformedLaterFrame)
    {
        var payload = CabinetThumbnailImages.Gif();
        if (malformedLaterFrame) payload[39] = 0;
        using var fixture = new WavePcmFileFixture(payload);

        var result = await AweOperations.PrepareArchivePreviewAsync(
            ImageRequest(fixture.PreparedPath, 1), TestContext.Current.CancellationToken);

        var image = Assert.IsType<CanvasImage>(result.Image);
        Assert.Equal((1, 1, 32), (image.Width, image.Height, image.Depth));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, image.Rgba);
        Assert.False(result.Wave);
        Assert.Null(result.Waveform);
        Assert.Null(result.MediaMetadata);
        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>Header admission reports the localized area failure before decoding the deliberately absent pixel rows.</summary>
    /// <param name="width">Declared image width.</param>
    /// <param name="height">Declared image height.</param>
    /// <param name="maximumPixels">The caller's limit, which cannot override managed RGBA-array representability.</param>
    [Theory]
    [InlineData(100, 100, 9_999L)]
    [InlineData(4096, 4097, 16_777_216L)]
    [InlineData(65_535, 65_535, long.MaxValue)]
    public async Task OversizedHeaderFailsBeforeMissingPixelsAreDecoded(int width, int height, long maximumPixels)
    {
        var payload = CabinetThumbnailImages.DeclaredBmp(width, height);
        using var fixture = new WavePcmFileFixture(payload);

        var failure = await Assert.ThrowsAsync<LocalizedPreviewException>(() =>
            AweOperations.PrepareArchivePreviewAsync(ImageRequest(fixture.PreparedPath, maximumPixels),
                TestContext.Current.CancellationToken));

        Assert.Equal("Archive.PixelLimit", failure.ResourceKey);
        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>A truncated admitted frame preserves its image decoder failure and releases the borrowed prepared file.</summary>
    [Fact]
    public async Task TruncatedAdmittedPixelsRemainAnImageFailure()
    {
        var payload = CabinetThumbnailImages.DeclaredBmp(2, 2);
        using var fixture = new WavePcmFileFixture(payload);

        await Assert.ThrowsAnyAsync<ImageFormatException>(() => AweOperations.PrepareArchivePreviewAsync(
            ImageRequest(fixture.PreparedPath, 4), TestContext.Current.CancellationToken));

        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>Full previews retain a thin image wider than thumbnail policy allows when its area fits the caller's limit.</summary>
    [Fact]
    public async Task PreviewDoesNotInheritTheThumbnailEdgeLimit()
    {
        const int width = 9001;
        var pixels = new byte[width * 4];
        for (var index = 0; index < width; index++)
        {
            pixels[index * 4] = (byte)(index % 251);
            pixels[index * 4 + 1] = 43;
            pixels[index * 4 + 2] = 71;
            pixels[index * 4 + 3] = 255;
        }
        var payload = ImageWriter.WritePngToMemory(width, 1, pixels);
        using var fixture = new WavePcmFileFixture(payload);

        var result = await AweOperations.PrepareArchivePreviewAsync(
            ImageRequest(fixture.PreparedPath, width), TestContext.Current.CancellationToken);

        var image = Assert.IsType<CanvasImage>(result.Image);
        Assert.Equal((width, 1, 32), (image.Width, image.Height, image.Depth));
        Assert.Equal(pixels, image.Rgba);
        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>Cancellation takes precedence over opening an existing image still held exclusively by its owner.</summary>
    [Fact]
    public async Task PreCanceledImageRequestDoesNotReopenOrChangeTheOwnedFile()
    {
        var payload = CabinetThumbnailImages.Gif();
        using var fixture = new WavePcmFileFixture(payload);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await canceled.CancelAsync();

        using (var owner = File.Open(fixture.PreparedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                AweOperations.PrepareArchivePreviewAsync(ImageRequest(fixture.PreparedPath, 1), canceled.Token));
            Assert.Equal(canceled.Token, failure.CancellationToken);
            Assert.Equal(payload.LongLength, owner.Length);
        }

        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>DDS remains decoded by the application adapter when its prepared filename has an unrelated suffix.</summary>
    [Fact]
    public async Task DdsAdapterPreservesItsChannelsAndBorrowedFile()
    {
        var payload = CabinetThumbnailImages.Dds();
        using var fixture = new WavePcmFileFixture(payload);

        var result = await AweOperations.PrepareArchivePreviewAsync(
            ImageRequest(fixture.PreparedPath, 1), TestContext.Current.CancellationToken);

        var image = Assert.IsType<CanvasImage>(result.Image);
        Assert.Equal((1, 1, 32), (image.Width, image.Height, image.Depth));
        Assert.Equal(new byte[] { 17, 34, 51, 128 }, image.Rgba);
        Assert.False(result.Wave);
        Assert.Null(result.MediaMetadata);
        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>Rejects unexpected media fallback so an identified image cannot pass through a permissive native probe.</summary>
    /// <param name="path">The existing fixture-owned path containing image bytes under a WAVE suffix.</param>
    /// <param name="maximumPixels">The inclusive pixel area permitted by the caller.</param>
    /// <returns>A request that fails if its image is misclassified as native audio or video.</returns>
    private static ArchivePreviewRequest ImageRequest(string path, long maximumPixels) => new(path, maximumPixels,
        static (_, _) => throw new InvalidOperationException("Identified image bytes must not use native media admission."));

    /// <summary>Checks that image preparation retired every cursor without deleting or changing caller-owned bytes.</summary>
    /// <param name="path">The exact prepared file borrowed by the operation.</param>
    /// <param name="expected">The independently authored small encoded payload.</param>
    /// <returns>Completion after exclusive reopening and an exact byte comparison.</returns>
    private static async Task AssertFileRetainedAndUnlockedAsync(string path, byte[] expected)
    {
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(expected.LongLength, exclusive.Length);
        var actual = new byte[expected.Length];
        await exclusive.ReadExactlyAsync(actual, TestContext.Current.CancellationToken);
        Assert.Equal(expected, actual);
    }
}
