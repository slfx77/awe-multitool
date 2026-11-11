using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Checks bounded encoded-input memory, persistent compatibility and borrowed snapshot retirement.</summary>
public sealed class LooseImageThumbnailStreamingTests
{
    /// <summary>An eight-MiB encoded input does not require a matching managed allocation on either storage path.</summary>
    /// <param name="cacheHit">Whether the measured request must retrieve already persisted artwork without decoding.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LargeEncodedMissAndHitKeepManagedAllocationBounded(bool cacheHit)
    {
        const int encodedLength = 8 * 1024 * 1024;
        var payload = CabinetThumbnailImages.Bmp();
        using var fixture = new LooseImageThumbnailFixture(payload);
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var token = TestContext.Current.CancellationToken;
        var producer = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache);
        var expected = producer.Produce(fixture.Reference, 2, token);
        using (var input = File.Open(fixture.SourcePath, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            input.SetLength(encodedLength);
            // Keep the tiny pixel surface while declaring the complete padded BMP file length.
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(2), encodedLength);
            input.Write(payload);
        }
        if (cacheHit)
        {
            producer.Produce(fixture.Reference, 2, token);
            producer = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache,
                LooseImageThumbnailProducer.RecipeVersion, (_, _) => throw new InvalidOperationException("A cache hit decoded."));
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var actual = producer.Produce(fixture.Reference, 2, token);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        TestContext.Current.TestOutputHelper?.WriteLine($"Loose thumbnail snapshot: cacheHit={cacheHit}, encodedBytes={encodedLength}, allocatedBytes={allocated}.");

        Assert.InRange(allocated, 0, 1024 * 1024);
        Assert.Equal(expected.Pixels.ToArray(), actual.Pixels.ToArray());
        using var exclusive = File.Open(fixture.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>The borrowed immutable input closes before success, decode failure or cancellation is returned.</summary>
    /// <param name="outcome">The real decode boundary's terminal outcome.</param>
    [Theory]
    [InlineData("success")]
    [InlineData("failure")]
    [InlineData("canceled")]
    public void SnapshotRetiresBeforePublicationOrFailure(string outcome)
    {
        using var fixture = new LooseImageThumbnailFixture(CabinetThumbnailImages.Bmp());
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Stream? borrowed = null;
        var failure = new InvalidDataException("Deliberate thumbnail decoder failure.");
        var producer = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache,
            LooseImageThumbnailProducer.RecipeVersion, (input, name) =>
            {
                borrowed = input;
                Assert.True(input.CanRead);
                Assert.True(input.CanSeek);
                Assert.False(input.CanWrite);
                Assert.Equal(0, input.Position);
                if (outcome == "failure") throw failure;
                var image = LooseImageFile.DecodeStream(input, name, cancellation.Token);
                if (outcome == "canceled") cancellation.Cancel();
                return image;
            });

        if (outcome == "failure")
            Assert.Same(failure, Assert.Throws<InvalidDataException>(() => producer.Produce(fixture.Reference, 2, cancellation.Token)));
        else if (outcome == "canceled")
            Assert.Equal(cancellation.Token, Assert.Throws<OperationCanceledException>(() =>
                producer.Produce(fixture.Reference, 2, cancellation.Token)).CancellationToken);
        else
            Assert.Equal(255, producer.Produce(fixture.Reference, 2, cancellation.Token).Pixels.Span[0]);

        Assert.NotNull(borrowed);
        Assert.False(borrowed.CanRead);
        Assert.False(borrowed.CanSeek);
        Assert.Throws<ObjectDisposedException>(() => borrowed.ReadByte());
        var stored = Directory.GetFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories);
        if (outcome == "success") Assert.Single(stored);
        else Assert.Empty(stored);
        var next = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache)
            .Produce(fixture.Reference, 2, TestContext.Current.CancellationToken);
        Assert.Equal(255, next.Pixels.Span[0]);
        using var exclusive = File.Open(fixture.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>Entries written with the prior raw-payload digest and field encoding remain exact persistent hits.</summary>
    [Fact]
    public void ExistingRawPayloadCacheIdentityRemainsReadable()
    {
        var payload = CabinetThumbnailImages.Bmp();
        using var fixture = new LooseImageThumbnailFixture(payload);
        var token = TestContext.Current.CancellationToken;
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var expected = CanvasThumbnailer.Fit(LooseImageFile.Decode(payload, "image", token), 2, cancellationToken: token);
        using var identity = new MemoryStream();
        using (var writer = new BinaryWriter(identity, new UTF8Encoding(false, true), leaveOpen: true))
        {
            // Deliberately retain the pre-streaming wire identity, including its literal recipe and raw digest.
            writer.Write("awt-loose-thumbnail-key-v1");
            writer.Write("awt-loose-image-first-frame-canvas-fit-v2");
            writer.Write(Path.GetFullPath(fixture.Reference.SourcePath));
            writer.Write(fixture.Reference.Name);
            writer.Write(fixture.Reference.RelativeDirectory);
            writer.Write("companions:none");
            writer.Write((int)fixture.Reference.Origin);
            writer.Write(fixture.Reference.ChunkId);
            writer.Write(fixture.Reference.Offset);
            writer.Write(fixture.Reference.Length);
            writer.Write(2);
            writer.Write(SHA256.HashData(payload));
        }
        var storage = cache.TryOpen(token);
        Assert.NotNull(storage);
        var key = new ThumbnailCacheKey(identity.GetBuffer().AsSpan(0, checked((int)identity.Length)));
        Assert.True(storage.TryStore(key, new DecodedImage(expected.Width, expected.Height, expected.Rgba), token));
        var producer = new LooseImageThumbnailProducer(LooseTextureSource.Instance, cache,
            LooseImageThumbnailProducer.RecipeVersion, (_, _) => throw new InvalidOperationException("The legacy entry missed."));

        var actual = producer.Produce(fixture.Reference, 2, token);

        Assert.Equal(expected.Rgba, actual.Pixels.ToArray());
        Assert.Single(Directory.GetFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories));
    }
}
