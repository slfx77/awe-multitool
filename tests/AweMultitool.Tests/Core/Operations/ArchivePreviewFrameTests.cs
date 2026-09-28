using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;
using Slfx77.Multitool.Core.Concurrency;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks explicit stored archive frames, bounded discovery and shared subresource ownership.</summary>
public sealed class ArchivePreviewFrameTests
{
    /// <summary>Selection returns the stored blue second frame while keeping first-frame pixels and original export bytes intact.</summary>
    [Fact]
    public async Task StoredFramesRemainDistinctAndOriginalInputUnchanged()
    {
        var bytes = CabinetThumbnailImages.Gif();
        using var fixture = new ArchivePreviewFileFixture(bytes);
        var token = TestContext.Current.CancellationToken;
        var first = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(fixture.PreparedPath, 1), token);
        var firstPixels = Assert.IsType<CanvasImage>(first.Image);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, firstPixels.Rgba);
        Assert.Equal(0, first.FrameIndex);
        var frames = Assert.IsType<ImageFrameInspection>(first.Frames);
        Assert.Equal(2, frames.FrameCount);
        Assert.True(frames.IsComplete);
        Assert.Null(first.FrameDiagnostic);
        Assert.Null(first.Mips);

        var second = await AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 1, frameIndex: 1), token);
        Assert.Equal(1, second.FrameIndex);
        Assert.Equal(0, second.Level);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, Assert.IsType<CanvasImage>(second.Image).Rgba);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, firstPixels.Rgba);
        using var exclusive = File.Open(fixture.PreparedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var actual = new byte[bytes.Length];
        await exclusive.ReadExactlyAsync(actual, token);
        Assert.Equal(bytes, actual);
    }

    /// <summary>A malformed descriptor after the complete first frame reports discovery failure without rejecting the first preview.</summary>
    [Fact]
    public async Task MalformedLaterDescriptorKeepsFirstFrame()
    {
        byte[] bytes = [.. CabinetThumbnailImages.Gif().AsSpan(0, 34), 44, 0, 0];
        using var fixture = new ArchivePreviewFileFixture(bytes);
        var first = await AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 1,
                static (_, _) => throw new InvalidOperationException("An identified image cannot use media fallback.")),
            TestContext.Current.CancellationToken);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Assert.IsType<CanvasImage>(first.Image).Rgba);
        Assert.Null(first.Frames);
        Assert.False(string.IsNullOrWhiteSpace(first.FrameDiagnostic));
        Assert.Null(first.MediaMetadata);
    }

    /// <summary>The frame-count ceiling limits discovery while preserving the established first-frame result.</summary>
    [Fact]
    public async Task FrameCountLimitRetainsFirstAndRejectsUnadmittedSelection()
    {
        using var fixture = new ArchivePreviewFileFixture(CabinetThumbnailImages.Gif());
        var token = TestContext.Current.CancellationToken;
        var first = await AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 1, maximumImageFrames: 1), token);
        Assert.NotNull(first.Image);
        var frames = Assert.IsType<ImageFrameInspection>(first.Frames);
        Assert.Equal(1, frames.FrameCount);
        Assert.Equal(ImageFrameInspectionStatus.FrameLimit, frames.Status);
        Assert.False(string.IsNullOrWhiteSpace(first.FrameDiagnostic));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 1, frameIndex: 1, maximumImageFrames: 1), token));
    }

    /// <summary>The aggregate policy includes decoded frames, scratch and returned pixels rather than only the selected frame.</summary>
    [Fact]
    public async Task DecodedBudgetRetainsAdmittedPrefixAndRejectsLargerSelection()
    {
        using var fixture = new ArchivePreviewFileFixture(CabinetThumbnailImages.Gif());
        var token = TestContext.Current.CancellationToken;
        var first = await AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 1, maximumDecodedFrameBytes: 12), token);
        Assert.NotNull(first.Image);
        var frames = Assert.IsType<ImageFrameInspection>(first.Frames);
        Assert.Equal(1, frames.FrameCount);
        Assert.Equal(ImageFrameInspectionStatus.MemoryLimit, frames.Status);
        Assert.False(string.IsNullOrWhiteSpace(first.FrameDiagnostic));
        await Assert.ThrowsAsync<NotSupportedException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 1, frameIndex: 1, maximumDecodedFrameBytes: 12), token));
    }

    /// <summary>A stored DDS never acquires ordinary-image frames or a native-media fallback through this operation.</summary>
    [Fact]
    public async Task DdsDoesNotAcceptOrdinaryFrameSelection()
    {
        using var fixture = new ArchivePreviewFileFixture(CabinetThumbnailImages.Dds());
        var token = TestContext.Current.CancellationToken;
        var top = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(fixture.PreparedPath, 1), token);
        Assert.Null(top.Frames);
        Assert.Null(top.FrameDiagnostic);
        Assert.Equal(0, top.FrameIndex);
        await Assert.ThrowsAsync<NotSupportedException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 1,
                static (_, _) => throw new InvalidOperationException("DDS cannot use media fallback."), frameIndex: 1), token));
    }

    /// <summary>Legacy mip requests and new frame requests share one decoder slot and cannot publish an obsolete result.</summary>
    [Fact]
    public async Task FrameAndMipRequestsUseOneLatestOnlyInput()
    {
        using var fixture = new ArchivePreviewFileFixture(CabinetThumbnailImages.Gif());
        using var latest = new LatestOnlyJob();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replacementStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var testToken = TestContext.Current.CancellationToken;
        await using var input = new ArchiveImagePreviewInput(new ArchivePreviewRequest(fixture.PreparedPath, 1,
                maximumImageBytes: 64, maximumImageFrames: 7, maximumDecodedFrameBytes: 32), new MediaInputOwner(),
            async (request, token) =>
            {
                Assert.Equal(7, request.MaximumImageFrames);
                Assert.Equal(32L, request.MaximumDecodedFrameBytes);
                Assert.Equal(64L, request.MaximumImageBytes);
                if (request.FrameIndex == 1)
                {
                    started.SetResult();
                    await release.Task.WaitAsync(testToken);
                    return await AweOperations.PrepareArchivePreviewAsync(request, testToken);
                }
                replacementStarted.SetResult();
                return await AweOperations.PrepareArchivePreviewAsync(request, token);
            }, testToken);
        var published = new List<(int Level, int Frame)>();
        var old = latest.RunOnContextAsync(token => input.ReadSubresourceAsync(0, 1, token),
            result => published.Add((result.Level, result.FrameIndex)), testToken);
        var replacement = Task.CompletedTask;
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(30), testToken);
            replacement = latest.RunOnContextAsync(token => input.ReadLevelAsync(0, token),
                result => published.Add((result.Level, result.FrameIndex)), testToken);
            Assert.False(replacementStarted.Task.IsCompleted);
            Assert.False(old.IsCompleted);
            Assert.Empty(published);
        }
        finally { release.TrySetResult(); }
        await Task.WhenAll(old, replacement);
        Assert.True(replacementStarted.Task.IsCompletedSuccessfully);
        Assert.Equal((0, 0), Assert.Single(published));
    }
}
