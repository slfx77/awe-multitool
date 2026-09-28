using System.Buffers.Binary;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Formats.Audio;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Audio;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Separates large media admission from encoded-image limits without buffering source-sized fixture arrays.</summary>
public sealed class ArchivePreviewMediaAdmissionTests
{
    private const long ImageByteLimit = 64L * 1024 * 1024;

    /// <summary>A WAVE larger than the former GUI cap retains portable timing and an independent bounded PCM cursor.</summary>
    /// <returns>Completion after metadata and initial samples are read and all borrowed file cursors have closed.</returns>
    [Fact]
    public async Task LargeWaveBypassesImageByteLimitAndRetainsInputForBoundedPcm()
    {
        const int sampleBytes = (int)ImageByteLimit + 2;
        var prefix = WavePcmFixture.Create([128, 255]);
        BinaryPrimitives.WriteInt32LittleEndian(prefix.AsSpan(4), sampleBytes + 36);
        BinaryPrimitives.WriteInt32LittleEndian(prefix.AsSpan(40), sampleBytes);
        using var fixture = new ArchivePreviewFileFixture(prefix, sampleBytes + 44L);
        var token = TestContext.Current.CancellationToken;
        var result = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(
            fixture.PreparedPath, 1,
            static (_, _) => throw new InvalidOperationException("A recognized WAVE must retain its portable metadata route."),
            maximumImageBytes: ImageByteLimit), token);

        Assert.True(result.Wave);
        Assert.Null(result.Image);
        var metadata = Assert.IsType<MediaFileMetadata>(result.MediaMetadata);
        Assert.Equal(TimeSpan.FromSeconds(sampleBytes / 1000d), metadata.Duration);
        Assert.Equal(1, metadata.AudioTrackCount);
        Assert.Equal(0, metadata.VideoTrackCount);
        await using (var input = File.OpenRead(fixture.PreparedPath))
        await using (var source = await PcmWaveReader.OpenAsync(input, leaveOpen: true, cancellationToken: token))
        {
            var samples = new float[2];
            Assert.Equal(2, await source.ReadAsync(samples, token));
            Assert.Equal(0f, samples[0]);
            Assert.Equal(127f / 128, samples[1]);
        }
        await AssertRetainedAsync(fixture, prefix, sampleBytes + 44L);
    }

    /// <summary>An unknown image format above the image cap still reaches the existing native audio/video inspector.</summary>
    /// <returns>Completion after native admission and verification that the prepared input remains caller-owned.</returns>
    [Fact]
    public async Task LargeUnknownMediaReachesNativeAdmissionWithoutFilenameClassification()
    {
        var prefix = "original media requiring an application codec"u8.ToArray();
        using var fixture = new ArchivePreviewFileFixture(prefix, ImageByteLimit + 1);
        var expected = new MediaFileMetadata(TimeSpan.FromSeconds(12), 1, 1, 320, 240);
        var calls = 0;
        var token = TestContext.Current.CancellationToken;
        var result = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(
            fixture.PreparedPath, 1, (path, cancellation) =>
            {
                Assert.Equal(fixture.PreparedPath, path);
                Assert.Equal(token, cancellation);
                Assert.Equal(ImageByteLimit + 1, new FileInfo(path).Length);
                calls++;
                return Task.FromResult(expected);
            }, maximumImageBytes: ImageByteLimit), token);

        Assert.Equal(1, calls);
        Assert.Same(expected, result.MediaMetadata);
        Assert.False(result.Wave);
        Assert.Null(result.Image);
        await AssertRetainedAsync(fixture, prefix, ImageByteLimit + 1);
    }

    /// <summary>Recognized ordinary images, DDS and canvases above the retained encoded-image cap cannot fall through to native playback.</summary>
    /// <param name="format">The actual source signature; every fixture deliberately has a .bin suffix.</param>
    /// <returns>Completion after the localized byte-limit result and borrowed-file checks.</returns>
    [Theory]
    [InlineData("bmp")]
    [InlineData("dds")]
    [InlineData("canvas")]
    public async Task EncodedImageLimitRemainsBeforePixelDecoding(string format)
    {
        var prefix = format switch
        {
            "bmp" => CabinetThumbnailImages.Bmp(),
            "dds" => CabinetThumbnailImages.Dds(),
            _ => "OmCv"u8.ToArray()
        };
        using var fixture = new ArchivePreviewFileFixture(prefix, ImageByteLimit + 1);
        var failure = await Assert.ThrowsAsync<LocalizedPreviewException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 4,
                static (_, _) => throw new InvalidOperationException("An identified image must not reach native media admission."),
                maximumImageBytes: ImageByteLimit), TestContext.Current.CancellationToken));

        Assert.Equal("Archive.ImageByteLimit", failure.ResourceKey);
        await AssertRetainedAsync(fixture, prefix, ImageByteLimit + 1);
    }

    /// <summary>The encoded-image limit is inclusive and omitted policy retains existing direct-request behavior.</summary>
    /// <param name="omitLimit">Whether the caller uses the original pixel-only request contract.</param>
    /// <returns>Completion after exact pixels and retained ownership are checked.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImageByteBoundaryAndDefaultPolicyPreserveExistingPixels(bool omitLimit)
    {
        var prefix = CabinetThumbnailImages.Bmp();
        using var fixture = new ArchivePreviewFileFixture(prefix);
        var result = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(
            fixture.PreparedPath, 2, maximumImageBytes: omitLimit ? null : prefix.Length), TestContext.Current.CancellationToken);

        var image = Assert.IsType<CanvasImage>(result.Image);
        Assert.Equal((2, 1), (image.Width, image.Height));
        Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 0, 255, 255 }, image.Rgba);
        await AssertRetainedAsync(fixture, prefix, prefix.Length);
    }

    /// <summary>Admitting encoded bytes does not bypass the independent decoded-pixel limit.</summary>
    /// <returns>Completion after the existing pixel-limit failure and source ownership are checked.</returns>
    [Fact]
    public async Task ImagePixelLimitStillAppliesWithinByteBudget()
    {
        var prefix = CabinetThumbnailImages.Bmp();
        using var fixture = new ArchivePreviewFileFixture(prefix);
        var failure = await Assert.ThrowsAsync<LocalizedPreviewException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 1, maximumImageBytes: prefix.Length),
            TestContext.Current.CancellationToken));

        Assert.Equal("Archive.PixelLimit", failure.ResourceKey);
        await AssertRetainedAsync(fixture, prefix, prefix.Length);
    }

    /// <summary>A late native media result cannot survive cancellation merely because its source exceeds the former cap.</summary>
    /// <returns>Completion after canceled admission and retained prepared-file ownership are verified.</returns>
    [Fact]
    public async Task LargeNativeAdmissionCancellationPreservesPreparedInput()
    {
        var prefix = "native media with canceled admission"u8.ToArray();
        using var fixture = new ArchivePreviewFileFixture(prefix, ImageByteLimit + 1);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 1, async (_, token) =>
            {
                Assert.Equal(cancellation.Token, token);
                await cancellation.CancelAsync();
                return new MediaFileMetadata(TimeSpan.FromSeconds(1), 1, 0);
            }, maximumImageBytes: ImageByteLimit), cancellation.Token));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        await AssertRetainedAsync(fixture, prefix, ImageByteLimit + 1);
    }

    /// <summary>Only an explicitly supplied positive encoded-image ceiling changes a request's original policy.</summary>
    [Fact]
    public void RequestRetainsOptionalImageBytePolicy()
    {
        var path = Path.Combine(Path.GetTempPath(), "unused-archive-preview.bin");
        Assert.Null(new ArchivePreviewRequest(path, 1).MaximumImageBytes);
        Assert.Equal(ImageByteLimit, new ArchivePreviewRequest(path, 1, maximumImageBytes: ImageByteLimit).MaximumImageBytes);
        Assert.Throws<ArgumentOutOfRangeException>(() => new ArchivePreviewRequest(path, 1, maximumImageBytes: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ArchivePreviewRequest(path, 1, maximumImageBytes: -1));
    }

    /// <summary>Checks exact small authored bytes and an exclusive reopen without reading the large sparse extent.</summary>
    /// <param name="fixture">The original file owner, which remains responsible for deletion.</param>
    /// <param name="prefix">The complete small prefix authored independently of the operation.</param>
    /// <param name="length">The expected logical extent.</param>
    /// <returns>Completion after metadata and prefix verification release the exclusive file cursor.</returns>
    private static async Task AssertRetainedAsync(ArchivePreviewFileFixture fixture, byte[] prefix, long length)
    {
        using var retained = new FileStream(fixture.PreparedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(length, retained.Length);
        var actual = new byte[prefix.Length];
        await retained.ReadExactlyAsync(actual, TestContext.Current.CancellationToken);
        Assert.Equal(prefix, actual);
    }
}
