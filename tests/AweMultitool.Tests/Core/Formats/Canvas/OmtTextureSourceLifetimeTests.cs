using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Tests.Core.Formats.Canvas;

/// <summary>Checks retained handle ownership, independent cursors, cancellation, and serialized cache retirement.</summary>
public sealed class OmtTextureSourceLifetimeTests
{
    /// <summary>Concurrent occurrence reads must preserve original pixels, alpha, and exact leaf bytes.</summary>
    [Fact]
    public async Task ConcurrentReadsUseIndependentCursorsAndMatchMaterializedSource()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fixture = new OmtThumbnailFixture();
        await File.WriteAllBytesAsync(fixture.Source.Path, fixture.Container, cancellationToken);
        await using var source = OmtTextureSource.Open(fixture.Source.Path);
        var expected = fixture.Source.Decode(fixture.Reference, cancellationToken);
        var encoded = OmtTextureSource.Encode(fixture.Payload, fixture.Reference.Name, cancellationToken);
        await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(() =>
        {
            for (var attempt = 0; attempt < 10; attempt++)
            {
                var image = source.Decode(fixture.Reference, cancellationToken);
                Assert.Equal(expected.Rgba, image.Rgba);
                Assert.Equal((expected.Width, expected.Height, expected.Depth), (image.Width, image.Height, image.Depth));
                Assert.Equal(fixture.Payload, source.ReadPayload(fixture.Reference, cancellationToken));
                var actualEncoded = source.Encode(fixture.Reference, cancellationToken);
                Assert.Equal((encoded.Width, encoded.Height, encoded.HasTransparency, encoded.HasSoftAlpha),
                    (actualEncoded.Width, actualEncoded.Height, actualEncoded.HasTransparency, actualEncoded.HasSoftAlpha));
                Assert.Equal(encoded.Png, actualEncoded.Png);
            }
        }, cancellationToken)));
    }

    /// <summary>Retirement racing independent readers permits admitted results or source rejection, never handle errors.</summary>
    [Fact]
    public async Task RetirementRacingReadersRejectsNewWorkAndDrainsTheHandle()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fixture = new OmtThumbnailFixture();
        await File.WriteAllBytesAsync(fixture.Source.Path, fixture.Container, cancellationToken);
        await using var source = OmtTextureSource.Open(fixture.Source.Path);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var expected = fixture.Source.Decode(fixture.Reference, cancellationToken);
        var readers = Enumerable.Range(0, 12).Select(_ => Task.Run(async () =>
        {
            await start.Task.WaitAsync(cancellationToken);
            for (var attempt = 0; attempt < 100; attempt++)
            {
                try
                {
                    Assert.Equal(expected.Rgba, source.Decode(fixture.Reference, cancellationToken).Rgba);
                }
                catch (ObjectDisposedException exception) when (exception.ObjectName == typeof(OmtTextureSource).FullName)
                {
                    return;
                }
            }
        }, cancellationToken)).ToArray();
        var retire = Task.Run(async () =>
        {
            await start.Task.WaitAsync(cancellationToken);
            await source.DisposeAsync();
        }, cancellationToken);
        start.SetResult();
        await Task.WhenAll(readers.Append(retire));
        Assert.Throws<ObjectDisposedException>(() => source.Decode(fixture.Reference, cancellationToken));
        Assert.Throws<ObjectDisposedException>(() => source.ReadPayload(fixture.Reference, cancellationToken));
        Assert.Throws<ObjectDisposedException>(() => source.ReadLive(cancellationToken));
        Assert.Throws<ObjectDisposedException>(() => source.Recover(cancellationToken));
        using var exclusive = File.Open(fixture.Source.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(fixture.Container.Length, exclusive.Length);
    }

    /// <summary>Pre-cancellation must not consume the source or prevent a subsequent ordinary read.</summary>
    [Fact]
    public async Task CanceledMethodsPreserveSourceAvailabilityAndTokenIdentity()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fixture = new OmtThumbnailFixture();
        await File.WriteAllBytesAsync(fixture.Source.Path, fixture.Container, cancellationToken);
        await using var source = OmtTextureSource.Open(fixture.Source.Path);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var token = cancellation.Token;
        Action[] canceledReads =
        [
            () => source.Decode(fixture.Reference, token),
            () => source.Encode(fixture.Reference, token),
            () => source.ReadPayload(fixture.Reference, token),
            () => source.ReadLive(token),
            () => source.Recover(token)
        ];
        foreach (var read in canceledReads)
            Assert.Equal(token, Assert.Throws<OperationCanceledException>(read).CancellationToken);
        Assert.Equal(fixture.Source.Decode(fixture.Reference, cancellationToken).Rgba, source.Decode(fixture.Reference, cancellationToken).Rgba);
    }

    /// <summary>References may not escape the retained container or select neighboring bytes.</summary>
    [Fact]
    public void InvalidOccurrencesDoNotLeakReadAdmission()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fixture = new OmtThumbnailFixture();
        File.WriteAllBytes(fixture.Source.Path, fixture.Container);
        using (var source = OmtTextureSource.Open(fixture.Source.Path))
        {
            Assert.Throws<ArgumentException>(() => source.Decode(fixture.Reference with { SourcePath = "other.omt" }, cancellationToken));
            Assert.Throws<ArgumentException>(() => source.Decode(fixture.Reference with { Origin = CanvasOrigin.LooseFile }, cancellationToken));
            Assert.Throws<ArgumentOutOfRangeException>(() => source.Decode(fixture.Reference with { Offset = -1 }, cancellationToken));
            Assert.Throws<ArgumentOutOfRangeException>(() => source.Decode(fixture.Reference with { Length = int.MaxValue }, cancellationToken));
            Assert.Throws<ArgumentOutOfRangeException>(() => source.Decode(fixture.Reference with { Length = 8 }, cancellationToken));
        }
        using var exclusive = File.Open(fixture.Source.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(fixture.Container.Length, exclusive.Length);
    }

    /// <summary>Changing a cache's container closes the previous handle and final disposal closes the current one.</summary>
    [Fact]
    public void CacheReplacementAndDisposalReleaseOwnedHandles()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fixture = new OmtThumbnailFixture();
        File.WriteAllBytes(fixture.Source.Path, fixture.Container);
        var secondPath = Path.Combine(fixture.Root, "second.omt");
        File.WriteAllBytes(secondPath, fixture.Container);
        using (var cache = new TextureSourceCache())
        {
            var first = cache.Decode(fixture.Reference, cancellationToken);
            var second = cache.Decode(fixture.Reference with { SourcePath = secondPath }, cancellationToken);
            Assert.Equal(first.Rgba, second.Rgba);
            using var firstExclusive = File.Open(fixture.Source.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.Equal(fixture.Container.Length, firstExclusive.Length);
        }
        using var secondExclusive = File.Open(secondPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(fixture.Container.Length, secondExclusive.Length);
    }

    /// <summary>A failed replacement closes the old handle and leaves the cache able to retry.</summary>
    [Fact]
    public void FailedCacheReplacementRetiresPreviousHandleAndCanRetry()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fixture = new OmtThumbnailFixture();
        File.WriteAllBytes(fixture.Source.Path, fixture.Container);
        using var cache = new TextureSourceCache();
        var expected = cache.Decode(fixture.Reference, cancellationToken);
        var missing = fixture.Reference with { SourcePath = Path.Combine(fixture.Root, "missing.omt") };
        Assert.Throws<FileNotFoundException>(() => cache.Decode(missing, cancellationToken));
        using (var exclusive = File.Open(fixture.Source.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(fixture.Container.Length, exclusive.Length);
        Assert.Equal(expected.Rgba, cache.Decode(fixture.Reference, cancellationToken).Rgba);
        cache.Dispose();
        Assert.False(cache.Owns(fixture.Reference));
        Assert.Throws<ObjectDisposedException>(() => cache.Decode(fixture.Reference, cancellationToken));
        Assert.Throws<ObjectDisposedException>(() => cache.Encode(fixture.Reference, cancellationToken));
    }

    /// <summary>A job can await repeated cache disposal even after a synchronous owner has initiated retirement.</summary>
    [Fact]
    public async Task CacheAsyncRetirementRemainsIdempotentAfterSynchronousDisposal()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fixture = new OmtThumbnailFixture();
        await File.WriteAllBytesAsync(fixture.Source.Path, fixture.Container, cancellationToken);
        await using var cache = new TextureSourceCache();
        Assert.Equal(fixture.Source.Decode(fixture.Reference, cancellationToken).Rgba, cache.Decode(fixture.Reference, cancellationToken).Rgba);
        BeginSynchronousRetirement(cache);
        await cache.DisposeAsync();
        BeginSynchronousRetirement(cache);
        await cache.DisposeAsync();
        Assert.False(cache.Owns(fixture.Reference));
        Assert.Throws<ObjectDisposedException>(() => cache.Decode(fixture.Reference, cancellationToken));
        Assert.Throws<ObjectDisposedException>(() => cache.Encode(fixture.Reference, cancellationToken));
        using var exclusive = File.Open(fixture.Source.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(fixture.Container.Length, exclusive.Length);
    }

    /// <summary>A rejected scene-art directory cannot leak the source opened by its factory.</summary>
    [Fact]
    public void MalformedSceneArtDirectoryReleasesItsOpenedHandle()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fixture = new OmtThumbnailFixture();
        File.WriteAllBytes(fixture.Source.Path, fixture.Container);
        var entry = new SceneEntry
        {
            Path = Path.Combine(fixture.Root, "scene.scn"),
            Stem = "scene",
            RelativePath = "scene.scn",
            Generation = SceneGeneration.Generation2,
            ArtContainer = fixture.Source.Path
        };
        Assert.Throws<InvalidDataException>(() => SceneArtLibrary.ForScene(entry, fixture.Root, cancellationToken));
        using var exclusive = File.Open(fixture.Source.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(fixture.Container.Length, exclusive.Length);
    }

    /// <summary>Exercises synchronous retirement explicitly so the asynchronous test can verify a later drain of the same source.</summary>
    /// <param name="cache">The cache whose synchronous owner initiates retirement.</param>
    private static void BeginSynchronousRetirement(TextureSourceCache cache) => cache.Dispose();
}
