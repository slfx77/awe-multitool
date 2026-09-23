using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Audio;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks registered archive preview admission, decoded pixels and borrowed prepared-file ownership.</summary>
public sealed class ArchivePreviewOperationTests
{
    /// <summary>Independently expected straight RGBA pixels in top-left row order, including partial transparency.</summary>
    private static readonly byte[] ImagePixels =
    [
        31, 47, 59, 255, 71, 83, 97, 128,
        101, 113, 127, 255, 131, 149, 163, 64
    ];

    /// <summary>Captures the caller's path and positive limit without opening a file or accepting an unusable request.</summary>
    [Fact]
    public void RequestRetainsItsInputsAndRejectsInvalidLimits()
    {
        var path = Path.Combine(Path.GetTempPath(), $"AweMultitool.ArchivePreview.{Guid.NewGuid():N}.missing");
        var request = new ArchivePreviewRequest(path, long.MaxValue);
        Assert.Equal(path, request.PreparedPath);
        Assert.Equal(long.MaxValue, request.MaximumPreviewPixels);
        Assert.False(File.Exists(path));
        Assert.Throws<ArgumentNullException>(() => new ArchivePreviewRequest(null!, 1));
        Assert.Throws<ArgumentException>(() => new ArchivePreviewRequest(string.Empty, 1));
        Assert.Throws<ArgumentException>(() => new ArchivePreviewRequest(" \t", 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ArchivePreviewRequest(path, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ArchivePreviewRequest(path, -1));
    }

    /// <summary>Preserves native WAVE admission when a compressed or extensible format has no shared PCM waveform decoder.</summary>
    /// <param name="tag">The native format outside the shared PCM reader's supported subset.</param>
    /// <param name="bits">The sample width declared by the synthetic native payload.</param>
    [Theory]
    [InlineData(WaveFormatTag.MsAdpcm, 4)]
    [InlineData(WaveFormatTag.Extensible, 16)]
    public async Task NativeWaveFormatsRemainAdmittedWithoutWaveform(WaveFormatTag tag, ushort bits)
    {
        var token = TestContext.Current.CancellationToken;
        var payload = WavePcmFixture.Create([1, 2, 3, 4], tag, bits);
        using var fixture = new WavePcmFileFixture(payload);

        var result = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(fixture.PreparedPath, 1), token);

        Assert.True(result.Wave);
        Assert.Null(result.Image);
        Assert.Null(result.Waveform);
        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>The returned waveform factory opens separate sample cursors after all preview inspection streams have closed.</summary>
    [Fact]
    public async Task PcmWaveformFactoryHasIndependentOwnedCursors()
    {
        var token = TestContext.Current.CancellationToken;
        var payload = WavePcmFixture.Create([0, 128, 192], surroundingChunks: true);
        using var fixture = new WavePcmFileFixture(payload);
        var result = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(fixture.PreparedPath, 1), token);
        Assert.True(result.Wave);
        Assert.Null(result.Image);
        var factory = result.Waveform;
        Assert.NotNull(factory);
        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);

        await using (var first = await factory(token))
        await using (var second = await factory(token))
        {
            var sample = new float[1];
            Assert.Equal(1, await first.ReadAsync(sample, token));
            Assert.Equal(-1f, sample[0]);
            Assert.Equal(1, await first.ReadAsync(sample, token));
            Assert.Equal(0f, sample[0]);
            Assert.Equal(1, await second.ReadAsync(sample, token));
            Assert.Equal(-1f, sample[0]);
        }

        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>Sniffs PNG contents under the prepared WAVE suffix and returns exact decoded pixels at the inclusive area limit.</summary>
    [Fact]
    public async Task PngAtPixelLimitReturnsExactPixels()
    {
        var payload = ImageWriter.WritePngToMemory(2, 2, ImagePixels);
        using var fixture = new WavePcmFileFixture(payload);

        var result = await AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 4), TestContext.Current.CancellationToken);

        Assert.False(result.Wave);
        Assert.Null(result.Waveform);
        var image = Assert.IsType<CanvasImage>(result.Image);
        Assert.Equal((2, 2, 32), (image.Width, image.Height, image.Depth));
        Assert.Equal(ImagePixels, image.Rgba);
        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>Rejects an identified image above the caller's area limit while preserving its localization key and prepared bytes.</summary>
    [Fact]
    public async Task ImageAbovePixelLimitRetainsLocalizedFailureAndFile()
    {
        var payload = ImageWriter.WritePngToMemory(2, 2, ImagePixels);
        using var fixture = new WavePcmFileFixture(payload);

        var failure = await Assert.ThrowsAsync<LocalizedPreviewException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 3), TestContext.Current.CancellationToken));

        Assert.Equal("Archive.PixelLimit", failure.ResourceKey);
        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>Unsupported prepared contents report the existing no-preview key and leave their file available to its owner.</summary>
    [Fact]
    public async Task UnknownContentsRetainLocalizedFailureAndFile()
    {
        var payload = "not an image or WAVE"u8.ToArray();
        using var fixture = new WavePcmFileFixture(payload);

        var failure = await Assert.ThrowsAsync<LocalizedPreviewException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 4), TestContext.Current.CancellationToken));

        Assert.Equal("Archive.NoPreview", failure.ResourceKey);
        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>A pre-canceled registered request preserves its token before attempting to open a nonexistent prepared file.</summary>
    [Fact]
    public async Task PreCanceledRequestDoesNotOpenMissingFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"AweMultitool.ArchivePreview.{Guid.NewGuid():N}.missing");
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await canceled.CancelAsync();

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(path, 1), canceled.Token));

        Assert.Equal(canceled.Token, failure.CancellationToken);
        Assert.False(File.Exists(path));
    }

    /// <summary>Proves the operation released its file cursors without deleting or rewriting the caller's prepared contents.</summary>
    /// <param name="path">The exact immutable path borrowed by the operation.</param>
    /// <param name="expected">The complete small fixture payload that must remain unchanged.</param>
    /// <returns>Completion after an exclusive reopen and byte-for-byte comparison.</returns>
    private static async Task AssertFileRetainedAndUnlockedAsync(string path, byte[] expected)
    {
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(expected.LongLength, exclusive.Length);
        var actual = new byte[expected.Length];
        await exclusive.ReadExactlyAsync(actual, TestContext.Current.CancellationToken);
        Assert.Equal(expected, actual);
    }
}
