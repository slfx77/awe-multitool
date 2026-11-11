using System.Buffers.Binary;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using Slfx77.Multitool.Core.Caching;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Verifies persistent loose-image artwork against the existing decoder and real source changes.</summary>
public sealed class LooseImageThumbnailProducerTests
{
    /// <summary>A reopened cache skips decoding while retaining the existing first-frame, alpha and fitting pixels.</summary>
    /// <param name="format">The fixture bytes, deliberately stored under the same misleading extension.</param>
    /// <param name="cellPixels">The downscale or integer-upscale edge.</param>
    [Theory]
    [InlineData("png", 1)]
    [InlineData("png", 96)]
    [InlineData("bmp", 2)]
    [InlineData("dds", 1)]
    [InlineData("gif", 1)]
    public void ReopenedCachePreservesExistingDecoderAndFitting(string format, int cellPixels)
    {
        var payload = format switch
        {
            "png" => CabinetThumbnailImages.Png(),
            "dds" => CabinetThumbnailImages.Dds(),
            "gif" => CabinetThumbnailImages.Gif(),
            _ => CabinetThumbnailImages.Bmp()
        };
        using var fixture = new LooseImageThumbnailFixture(payload);
        var source = LooseTextureSource.Instance;
        var expected = CanvasThumbnailer.Fit(source.Decode(fixture.Reference, TestContext.Current.CancellationToken), cellPixels, cancellationToken: TestContext.Current.CancellationToken);
        var token = TestContext.Current.CancellationToken;
        var first = new LooseImageThumbnailProducer(source, new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory))
            .Produce(fixture.Reference, cellPixels, token);
        var reopened = new LooseImageThumbnailProducer(source, new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory),
            LooseImageThumbnailProducer.RecipeVersion, (_, _) => throw new InvalidOperationException("A persistent hit decoded."));
        var hit = reopened.Produce(fixture.Reference, cellPixels, token);

        Assert.Equal((expected.Width, expected.Height), (hit.Width, hit.Height));
        Assert.Equal(expected.Rgba, first.Pixels.ToArray());
        Assert.Equal(expected.Rgba, hit.Pixels.ToArray());
        Assert.Single(Directory.GetFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories));
    }

    /// <summary>Equal length and timestamp cannot conceal changed image bytes from the persistent key.</summary>
    [Fact]
    public void SameSizeAndTimestampReplacementInvalidatesStoredArtwork()
    {
        using var fixture = new LooseImageThumbnailFixture(CabinetThumbnailImages.Bmp());
        var producer = new LooseImageThumbnailProducer(LooseTextureSource.Instance,
            new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory));
        var stamp = File.GetLastWriteTimeUtc(fixture.SourcePath);
        var token = TestContext.Current.CancellationToken;
        var first = producer.Produce(fixture.Reference, 2, token);
        File.WriteAllBytes(fixture.SourcePath, CabinetThumbnailImages.Bmp(48));
        File.SetLastWriteTimeUtc(fixture.SourcePath, stamp);
        var changed = producer.Produce(fixture.Reference, 2, token);

        Assert.Equal(stamp, File.GetLastWriteTimeUtc(fixture.SourcePath));
        Assert.Equal(fixture.Reference.Length, new FileInfo(fixture.SourcePath).Length);
        Assert.Equal(255, first.Pixels.Span[0]);
        Assert.Equal(48, changed.Pixels.Span[0]);
        Assert.Equal(2, Directory.GetFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories).Length);
    }

    /// <summary>Replacing the path during a miss cannot associate replacement pixels with the original content hash.</summary>
    [Fact]
    public void HashAndDecodeUseTheSameOwnedBytes()
    {
        var payload = CabinetThumbnailImages.Bmp();
        using var fixture = new LooseImageThumbnailFixture(payload);
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var producer = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache,
            LooseImageThumbnailProducer.RecipeVersion, (input, name) =>
            {
                File.WriteAllBytes(fixture.SourcePath, CabinetThumbnailImages.Bmp(64));
                var bytes = new byte[payload.Length];
                input.ReadExactly(bytes);
                Assert.Equal(payload, bytes);
                input.Position = 0;
                return LooseImageFile.DecodeStream(input, name, TestContext.Current.CancellationToken);
            });
        var first = producer.Produce(fixture.Reference, 2, TestContext.Current.CancellationToken);
        var current = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache)
            .Produce(fixture.Reference, 2, TestContext.Current.CancellationToken);

        Assert.Equal(255, first.Pixels.Span[0]);
        Assert.Equal(64, current.Pixels.Span[0]);
        Assert.Equal(2, Directory.GetFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories).Length);
    }

    /// <summary>Source location, source occurrence, device size and recipe are independent persistent inputs.</summary>
    /// <param name="field">The changed identity component.</param>
    [Theory]
    [InlineData("path")]
    [InlineData("name")]
    [InlineData("directory")]
    [InlineData("size")]
    [InlineData("recipe")]
    public void IdentityChangesCannotReuseDifferentArtwork(string field)
    {
        using var fixture = new LooseImageThumbnailFixture(CabinetThumbnailImages.Bmp());
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var token = TestContext.Current.CancellationToken;
        new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache).Produce(fixture.Reference, 2, token);
        var reference = fixture.Reference;
        if (field == "path")
        {
            var next = Path.Combine(fixture.Root, "other.sbg");
            File.Copy(fixture.SourcePath, next);
            reference = reference with { SourcePath = next };
        }
        if (field == "name") reference = reference with { Name = "other" };
        if (field == "directory") reference = reference with { RelativeDirectory = "nested" };
        var recipe = LooseImageThumbnailProducer.RecipeVersion + (field == "recipe" ? "-next" : string.Empty);
        var decodes = 0;
        var producer = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache, recipe,
            (input, name) => { decodes++; return LooseImageFile.DecodeStream(input, name, token); });
        producer.Produce(reference, field == "size" ? 4 : 2, token);

        Assert.Equal(1, decodes);
        Assert.Equal(2, Directory.GetFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories).Length);
    }

    /// <summary>Cancellation before work and after decoding never publishes an obsolete thumbnail.</summary>
    [Fact]
    public void CancellationPreventsCacheAndResultPublication()
    {
        using var fixture = new LooseImageThumbnailFixture(CabinetThumbnailImages.Png());
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var producer = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache);
        Assert.Throws<OperationCanceledException>(() => producer.Produce(fixture.Reference, 2, new CancellationToken(true)));
        Assert.False(Directory.Exists(fixture.CacheDirectory));
        using var cancellation = new CancellationTokenSource();
        var interrupted = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache,
            LooseImageThumbnailProducer.RecipeVersion, (input, name) =>
            {
                var result = LooseImageFile.DecodeStream(input, name, cancellation.Token);
                cancellation.Cancel();
                return result;
            });
        Assert.Throws<OperationCanceledException>(() => interrupted.Produce(fixture.Reference, 2, cancellation.Token));
        Assert.Empty(Directory.GetFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories));
        Assert.NotNull(producer.Produce(fixture.Reference, 2, TestContext.Current.CancellationToken));
    }

    /// <summary>Clearing the shared cache keeps issued pixels intact and forces the next miss to decode.</summary>
    [Fact]
    public void ClearRetainsIssuedArtworkAndAllowsRegeneration()
    {
        using var fixture = new LooseImageThumbnailFixture(CabinetThumbnailImages.Png());
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var token = TestContext.Current.CancellationToken;
        var producer = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache);
        var first = producer.Produce(fixture.Reference, 2, token);
        var original = first.Pixels.ToArray();
        Assert.True(cache.Clear(token));
        var decodes = 0;
        var next = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache,
            LooseImageThumbnailProducer.RecipeVersion, (input, name) => { decodes++; return LooseImageFile.DecodeStream(input, name, token); });
        var regenerated = next.Produce(fixture.Reference, 2, token);

        Assert.Equal(1, decodes);
        Assert.Equal(original, first.Pixels.ToArray());
        Assert.Equal(original, regenerated.Pixels.ToArray());
        Assert.Equal(LooseImageFile.Decode(fixture.SourcePath, TestContext.Current.CancellationToken).Rgba, original);
    }

    /// <summary>Unavailable or deliberately disabled persistence leaves the original image decoder usable.</summary>
    /// <param name="unavailable">Whether a regular file occupies the configured cache directory.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OptionalStorageFailurePreservesPixelParity(bool unavailable)
    {
        using var fixture = new LooseImageThumbnailFixture(CabinetThumbnailImages.Png());
        ApplicationThumbnailCache? cache = null;
        if (unavailable)
        {
            File.WriteAllText(fixture.CacheDirectory, "occupied");
            cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        }
        var result = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache)
            .Produce(fixture.Reference, 1, TestContext.Current.CancellationToken);
        var expected = CanvasThumbnailer.Fit(LooseImageFile.Decode(fixture.SourcePath, TestContext.Current.CancellationToken), 1, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(expected.Rgba, result.Pixels.ToArray());
        Assert.False(Directory.Exists(fixture.CacheDirectory));
        if (unavailable) Assert.NotNull(cache!.LastError);
    }

    /// <summary>A large encoded file streams its tiny real image instead of allocating a persistent payload copy.</summary>
    [Fact]
    public void OversizedEncodedFilePreservesUncachedStreamingPath()
    {
        var payload = CabinetThumbnailImages.Bmp();
        // The padded file remains a valid BMP, rather than relying on a decoder to ignore bfSize.
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(2), LooseImageThumbnailProducer.MaximumCachedPayloadBytes + 1);
        using var fixture = new LooseImageThumbnailFixture(payload);
        using (var stream = new FileStream(fixture.SourcePath, FileMode.Open, FileAccess.Write, FileShare.None))
            stream.SetLength(LooseImageThumbnailProducer.MaximumCachedPayloadBytes + 1L);
        var producer = new LooseImageThumbnailProducer(LooseTextureSource.Instance,
            new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory), LooseImageThumbnailProducer.RecipeVersion,
            (_, _) => throw new InvalidOperationException("The oversized file entered snapshot decoding."));
        var result = producer.Produce(fixture.Reference, 2, TestContext.Current.CancellationToken);

        Assert.Equal(255, result.Pixels.Span[0]);
        Assert.False(Directory.Exists(fixture.CacheDirectory));
        using var exclusive = new FileStream(fixture.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>Missing files and foreign records cannot return a warmed entry; malformed files never poison it.</summary>
    [Fact]
    public void SourceReadAndReferenceValidationPrecedeCacheHits()
    {
        using var fixture = new LooseImageThumbnailFixture(CabinetThumbnailImages.Bmp());
        var producer = new LooseImageThumbnailProducer(LooseTextureSource.Instance,
            new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory));
        var token = TestContext.Current.CancellationToken;
        producer.Produce(fixture.Reference, 2, token);
        Assert.Throws<ArgumentException>(() => producer.Produce(fixture.Reference with { Origin = CanvasOrigin.LiveChunk }, 2, token));
        File.Delete(fixture.SourcePath);
        Assert.Throws<FileNotFoundException>(() => producer.Produce(fixture.Reference, 2, token));
        File.WriteAllBytes(fixture.SourcePath, "not an image"u8.ToArray());
        Assert.ThrowsAny<SixLabors.ImageSharp.ImageFormatException>(() => producer.Produce(fixture.Reference, 2, token));
        Assert.Single(Directory.GetFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories));
    }
}
