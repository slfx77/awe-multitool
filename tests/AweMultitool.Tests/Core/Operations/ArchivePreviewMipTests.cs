using Slfx77.Multitool.Core.Concurrency;
using System.Buffers.Binary;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks authored archive mip pixels, tolerant top-level fallback and prepared-input retirement barriers.</summary>
public sealed class ArchivePreviewMipTests
{
    /// <summary>The registered operation reads stored lower pixels without modifying the original export payload.</summary>
    [Fact]
    public async Task AuthoredLevelRetainsPixelsAndOriginalBytes()
    {
        var bytes = TwoLevelDds();
        using var fixture = new ArchivePreviewFileFixture(bytes);
        var token = TestContext.Current.CancellationToken;
        var top = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(fixture.PreparedPath, 4), token);
        Assert.Equal(0, top.Level);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Assert.IsType<CanvasImage>(top.Image).Rgba[..4]);
        Assert.NotNull(top.Mips);
        Assert.Equal(new[] { (0, 2, 2), (1, 1, 1) }, top.Mips.Levels.Select(level => (level.Level, level.Width, level.Height)));
        Assert.Null(top.MipDiagnostic);

        var lower = await AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 4, mipLevel: 1), token);
        var pixels = Assert.IsType<CanvasImage>(lower.Image);
        Assert.Equal(1, lower.Level);
        Assert.Equal((1, 1), (pixels.Width, pixels.Height));
        Assert.Equal(new byte[] { 51, 102, 153, 128 }, pixels.Rgba);
        Assert.NotNull(lower.Mips);
        Assert.Null(lower.MipDiagnostic);
        using var exclusive = File.Open(fixture.PreparedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var retained = new byte[bytes.Length];
        await exclusive.ReadExactlyAsync(retained, token);
        Assert.Equal(bytes, retained);
    }

    /// <summary>A missing lower payload leaves the tolerant top image usable and gives a nonfatal selector diagnostic.</summary>
    [Fact]
    public async Task TruncatedLowerMipKeepsTopAndReportsUnavailableChain()
    {
        using var fixture = new ArchivePreviewFileFixture(TwoLevelDds()[..144]);
        var token = TestContext.Current.CancellationToken;
        var top = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(fixture.PreparedPath, 4), token);
        var pixels = Assert.IsType<CanvasImage>(top.Image);
        Assert.Equal((2, 2), (pixels.Width, pixels.Height));
        Assert.Equal(Enumerable.Repeat(new byte[] { 255, 0, 0, 255 }, 4).SelectMany(pixel => pixel), pixels.Rgba);
        Assert.Null(top.Mips);
        Assert.False(string.IsNullOrWhiteSpace(top.MipDiagnostic));
        await Assert.ThrowsAsync<InvalidDataException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 4, mipLevel: 1), token));
        Assert.True(File.Exists(fixture.PreparedPath));
    }

    /// <summary>An ordinary image cannot gain generated lower mips through the archive operation.</summary>
    [Fact]
    public async Task OrdinaryImageDoesNotOfferOrAcceptMips()
    {
        using var fixture = new ArchivePreviewFileFixture(CabinetThumbnailImages.Png());
        var token = TestContext.Current.CancellationToken;
        var top = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(fixture.PreparedPath, 4), token);
        Assert.NotNull(top.Image);
        Assert.Null(top.Mips);
        Assert.Null(top.MipDiagnostic);
        await Assert.ThrowsAsync<NotSupportedException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 4, mipLevel: 1), token));
    }

    /// <summary>Pane retirement or source replacement cancels publication but retains the file and lease until a reluctant reader stops.</summary>
    /// <param name="replaceSource">Whether the existing source lifetime is canceled before pane retirement.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetirementDrainsReadBeforeFileAndSourceRelease(bool replaceSource)
    {
        using var fixture = new ArchivePreviewFileFixture(TwoLevelDds());
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = new List<string>();
        var owner = new MediaInputOwner(
            new ArchiveImagePreviewTestOwner(() => { fixture.Dispose(); released.Add("file"); }),
            new ArchiveImagePreviewTestOwner(() => released.Add("source")));
        await using var input = new ArchiveImagePreviewInput(new ArchivePreviewRequest(fixture.PreparedPath, 4), owner,
            async (request, token) =>
            {
                started.SetResult(token);
                // Intentionally ignore read cancellation until the test releases this actual borrowed-file read.
                await release.Task.WaitAsync(TestContext.Current.CancellationToken);
                return await AweOperations.PrepareArchivePreviewAsync(request, TestContext.Current.CancellationToken);
            }, source.Token);
        var read = input.ReadLevelAsync(1, TestContext.Current.CancellationToken);
        try
        {
            var observed = await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancellationObserved = observed.Register(() => canceled.TrySetResult());
            if (replaceSource) await source.CancelAsync();
            var retirement = input.DisposeAsync().AsTask();
            await canceled.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Assert.True(observed.IsCancellationRequested);
            Assert.False(retirement.IsCompleted);
            Assert.Empty(released);
            Assert.True(File.Exists(fixture.PreparedPath));
            await Assert.ThrowsAsync<ObjectDisposedException>(() => input.ReadLevelAsync(0, TestContext.Current.CancellationToken));
            release.SetResult();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
            await retirement;
            Assert.Collection(released, item => Assert.Equal("file", item), item => Assert.Equal("source", item));
            Assert.False(File.Exists(fixture.PreparedPath));
        }
        finally { release.TrySetResult(); }
    }

    /// <summary>A queued replacement waits for reluctant work to drain and is the only level allowed to publish.</summary>
    [Fact]
    public async Task LatestLevelSupersedesCancellationIgnoringRead()
    {
        using var fixture = new ArchivePreviewFileFixture(TwoLevelDds());
        using var latest = new LatestOnlyJob();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replacementStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var input = new ArchiveImagePreviewInput(new ArchivePreviewRequest(fixture.PreparedPath, 4),
            new MediaInputOwner(), async (request, token) =>
            {
                if (request.MipLevel == 0)
                {
                    started.SetResult();
                    await release.Task.WaitAsync(TestContext.Current.CancellationToken);
                    return await AweOperations.PrepareArchivePreviewAsync(request, TestContext.Current.CancellationToken);
                }
                replacementStarted.SetResult();
                return await AweOperations.PrepareArchivePreviewAsync(request, token);
            }, TestContext.Current.CancellationToken);
        var applied = new List<int>();
        var old = latest.RunOnContextAsync(token => input.ReadLevelAsync(0, token), result => applied.Add(result.Level),
            TestContext.Current.CancellationToken);
        var replacement = Task.CompletedTask;
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            replacement = latest.RunOnContextAsync(token => input.ReadLevelAsync(1, token), result => applied.Add(result.Level),
                TestContext.Current.CancellationToken);
            Assert.False(replacementStarted.Task.IsCompleted);
            Assert.Empty(applied);
            Assert.False(old.IsCompleted);
        }
        finally { release.TrySetResult(); }
        await Task.WhenAll(old, replacement);
        Assert.True(replacementStarted.Task.IsCompletedSuccessfully);
        Assert.Equal(1, Assert.Single(applied));
    }

    /// <summary>Builds a two-level masked DDS from the established header fixture with independent red and translucent blue-gray pixels.</summary>
    /// <returns>A red 2×2 top level followed by one authored RGBA (51,102,153,128) pixel.</returns>
    private static byte[] TwoLevelDds()
    {
        var bytes = new byte[148];
        CabinetThumbnailImages.Dds().AsSpan(0, 128).CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 0x2100F);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), 2);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 2);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20), 8);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), 2);
        for (var index = 0; index < 4; index++)
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(128 + index * 4), 0xFFFF0000);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(144), 0x80336699);
        return bytes;
    }
}
