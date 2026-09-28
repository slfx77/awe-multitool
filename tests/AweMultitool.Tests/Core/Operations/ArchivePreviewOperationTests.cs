using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Audio;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Audio;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks registered archive preview admission, decoded pixels and borrowed prepared-file ownership.</summary>
public sealed class ArchivePreviewOperationTests
{
    /// <summary>Native audio and video retain verified track metadata over the same borrowed prepared bytes.</summary>
    /// <param name="audioTracks">The native inspector's actual audio tracks.</param>
    /// <param name="videoTracks">The native inspector's actual video tracks.</param>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    [InlineData(0, 1)]
    public async Task NativeInspectionRetainsPreparedFileAndTypedMetadata(int audioTracks, int videoTracks)
    {
        var payload = "independent native decoder fixture"u8.ToArray();
        using var fixture = new WavePcmFileFixture(payload);
        var expected = new MediaFileMetadata(TimeSpan.FromSeconds(12.5), audioTracks, videoTracks,
            videoTracks > 0 ? 320 : null, videoTracks > 0 ? 240 : null);
        var calls = 0;
        var token = TestContext.Current.CancellationToken;
        var request = new ArchivePreviewRequest(fixture.PreparedPath, 4, async (path, cancellation) =>
        {
            Assert.Equal(token, cancellation);
            Assert.Equal(fixture.PreparedPath, path);
            Assert.Equal(payload, await File.ReadAllBytesAsync(path, cancellation));
            calls++;
            return expected;
        });
        var result = await AweOperations.PrepareArchivePreviewAsync(request, token);
        Assert.Equal(1, calls);
        Assert.False(result.Wave);
        Assert.Null(result.Image);
        Assert.Same(expected, result.MediaMetadata);
        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>Unknown duration remains null while a native zero-duration track remains a real zero.</summary>
    /// <param name="knownZero">Whether the native backend supplied a verified zero-duration track.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeTimingDoesNotInventDuration(bool knownZero)
    {
        using var fixture = new WavePcmFileFixture("native fixture"u8.ToArray());
        TimeSpan? duration = knownZero ? TimeSpan.Zero : null;
        var result = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(fixture.PreparedPath, 1,
            (_, _) => Task.FromResult(new MediaFileMetadata(duration, 1, 0))), TestContext.Current.CancellationToken);
        Assert.Equal(duration, Assert.IsType<MediaFileMetadata>(result.MediaMetadata).Duration);
    }

    /// <summary>Unsupported native tracks preserve their explicit backend error without deleting caller-owned input.</summary>
    [Fact]
    public async Task NativeFailureDoesNotBecomeSuccessfulAdmission()
    {
        var payload = "unsupported native fixture"u8.ToArray();
        using var fixture = new WavePcmFileFixture(payload);
        var failure = new NotSupportedException("unsupported codec revision");
        var actual = await Assert.ThrowsAsync<NotSupportedException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 1, (_, _) => Task.FromException<MediaFileMetadata>(failure)),
            TestContext.Current.CancellationToken));
        Assert.Same(failure, actual);
        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>A file with no discovered media tracks cannot acquire a playback pane through an empty metadata response.</summary>
    [Fact]
    public async Task NativeFileWithoutTracksIsNotAdmitted()
    {
        using var fixture = new WavePcmFileFixture("no tracks"u8.ToArray());
        var failure = await Assert.ThrowsAsync<LocalizedPreviewException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 1,
                (_, _) => Task.FromResult(new MediaFileMetadata(null, 0, 0))), TestContext.Current.CancellationToken));
        Assert.Equal("Archive.NoPreview", failure.ResourceKey);
    }

    /// <summary>A late native result cannot be published after its preview lifetime is canceled.</summary>
    [Fact]
    public async Task NativeResultAfterCancellationIsRejected()
    {
        var payload = "canceled native fixture"u8.ToArray();
        using var fixture = new WavePcmFileFixture(payload);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 1, async (_, token) =>
            {
                Assert.Equal(canceled.Token, token);
                await canceled.CancelAsync();
                return new MediaFileMetadata(TimeSpan.FromSeconds(1), 1, 0);
            }), canceled.Token));
        Assert.Equal(canceled.Token, failure.CancellationToken);
        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);
    }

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

    /// <summary>Preserves WAVE metadata admission without requiring a portable PCM decoder or opening platform playback.</summary>
    /// <param name="tag">The native format outside the shared PCM reader's supported subset.</param>
    /// <param name="bits">The sample width declared by the synthetic native payload.</param>
    [Theory]
    [InlineData(WaveFormatTag.MsAdpcm, 4)]
    [InlineData(WaveFormatTag.Extensible, 16)]
    public async Task NativeWaveFormatsRetainMetadataWithoutSampleDecoding(WaveFormatTag tag, ushort bits)
    {
        var token = TestContext.Current.CancellationToken;
        var payload = WavePcmFixture.Create([1, 2, 3, 4], tag, bits);
        using var fixture = new WavePcmFileFixture(payload);

        var result = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(fixture.PreparedPath, 1,
            static (_, _) => throw new InvalidOperationException("Existing WAVE should not require a new platform probe.")), token);

        Assert.True(result.Wave);
        Assert.Null(result.Image);
        Assert.Equal(1, Assert.IsType<MediaFileMetadata>(result.MediaMetadata).AudioTrackCount);
        Assert.Equal(WaveFile.Read(payload).DisplayDuration, result.MediaMetadata.Duration);
        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);
    }

    /// <summary>Metadata inspection leaves the prepared file available to independent shared PCM readers.</summary>
    [Fact]
    public async Task PcmMetadataRetainsInputForIndependentOwnedCursors()
    {
        var token = TestContext.Current.CancellationToken;
        var payload = WavePcmFixture.Create([0, 128, 192], surroundingChunks: true);
        using var fixture = new WavePcmFileFixture(payload);
        var result = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(fixture.PreparedPath, 1), token);
        Assert.True(result.Wave);
        Assert.Null(result.Image);
        await AssertFileRetainedAndUnlockedAsync(fixture.PreparedPath, payload);

        await using (var firstInput = File.OpenRead(fixture.PreparedPath))
        await using (var secondInput = File.OpenRead(fixture.PreparedPath))
        await using (var first = await PcmWaveReader.OpenAsync(firstInput, leaveOpen: true, cancellationToken: token))
        await using (var second = await PcmWaveReader.OpenAsync(secondInput, leaveOpen: true, cancellationToken: token))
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
            new ArchivePreviewRequest(fixture.PreparedPath, 4,
                static (_, _) => throw new InvalidOperationException("Identified image bytes must not use native media admission.")),
            TestContext.Current.CancellationToken);

        Assert.False(result.Wave);
        Assert.Null(result.MediaMetadata);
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
