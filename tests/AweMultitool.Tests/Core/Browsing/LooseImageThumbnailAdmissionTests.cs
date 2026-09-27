// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Caching;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Exercises shared first-frame and allocation admission through the actual loose-image producer.</summary>
public sealed class LooseImageThumbnailAdmissionTests
{
    /// <summary>Malformed later frames are irrelevant to a static thumbnail in every storage path.</summary>
    /// <param name="storage">Cached, cache-disabled, or encoded input too large for a cache snapshot.</param>
    [Theory]
    [InlineData("cached")]
    [InlineData("disabled")]
    [InlineData("streamed")]
    public void AnimatedThumbnailDecodesOnlyTheFirstFrame(string storage)
    {
        var payload = CabinetThumbnailImages.Gif();
        payload[39] = 0;
        using var fixture = new LooseImageThumbnailFixture(payload);
        if (storage == "streamed") ExtendBeyondCacheBudget(fixture.SourcePath);
        var cache = storage == "disabled" ? null : new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var actual = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache)
            .Produce(fixture.Reference, 1, TestContext.Current.CancellationToken);
        Assert.Equal((1, 1), (actual.Width, actual.Height));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, actual.Pixels.ToArray());
        Assert.Equal(storage == "cached", Directory.Exists(fixture.CacheDirectory));
        using var exclusive = File.Open(fixture.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>Oversized declared dimensions are rejected before touching absent pixels, including streamed cache bypass.</summary>
    /// <param name="storage">The actual producer storage path.</param>
    /// <param name="width">Declared source width.</param>
    /// <param name="height">Declared source height.</param>
    [Theory]
    [InlineData("cached", 8193, 1)]
    [InlineData("disabled", 8193, 1)]
    [InlineData("streamed", 8193, 1)]
    [InlineData("cached", 4096, 4097)]
    [InlineData("disabled", 4096, 4097)]
    [InlineData("streamed", 4096, 4097)]
    public void DecodedDimensionsCannotBypassAdmission(string storage, int width, int height)
    {
        using var fixture = new LooseImageThumbnailFixture(CabinetThumbnailImages.DeclaredBmp(width, height));
        if (storage == "streamed") ExtendBeyondCacheBudget(fixture.SourcePath);
        var cache = storage == "disabled" ? null : new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var producer = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache);
        Assert.Throws<NotSupportedException>(() => producer.Produce(fixture.Reference, 1, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(fixture.CacheDirectory));
        using var exclusive = File.Open(fixture.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>Fitted output allocation is bounded even when persistent caching is disabled.</summary>
    /// <param name="useCache">Whether persistent storage was supplied.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExcessiveOutputEdgeFailsBeforeOpeningTheSource(bool useCache)
    {
        using var fixture = new LooseImageThumbnailFixture(CabinetThumbnailImages.Bmp());
        File.Delete(fixture.SourcePath);
        var cache = useCache ? new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory) : null;
        var producer = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache);
        Assert.Throws<ArgumentOutOfRangeException>(() => producer.Produce(fixture.Reference,
            LooseImageThumbnailProducer.MaximumCachedCellPixels + 1, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(fixture.CacheDirectory));
    }

    /// <summary>Adds unused trailing bytes to exercise streaming without allocating a large encoded test array.</summary>
    /// <param name="path">The fixture-owned image whose original header and first frame remain unchanged.</param>
    private static void ExtendBeyondCacheBudget(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.None);
        stream.SetLength(LooseImageThumbnailProducer.MaximumCachedPayloadBytes + 1L);
    }
}
