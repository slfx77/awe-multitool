// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Browsing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png.Chunks;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Tests.Core.Formats.Images;

/// <summary>Checks cancellable texture encoding without changing original PNG bytes, material alpha facts, or read identities.</summary>
public sealed class LooseImageEncodingCancellationTests
{
    /// <summary>Original PNG metadata and bytes survive while actual pixels determine cutout, soft, and opaque material flags.</summary>
    /// <param name="alpha">The second pixel's independently authored alpha; the first pixel is opaque.</param>
    /// <param name="transparent">Whether the encoded texture must report any transparent pixel.</param>
    /// <param name="soft">Whether the encoded texture must report an intermediate alpha value.</param>
    [Theory]
    [InlineData(0, true, false)]
    [InlineData(128, true, true)]
    [InlineData(255, false, false)]
    public void PngPassThroughPreservesMetadataAlphaFactsAndReadFingerprint(byte alpha, bool transparent, bool soft)
    {
        var payload = PngWithMetadata(alpha);
        using var fixture = new LooseImageThumbnailFixture(payload);
        using var content = new SourceReadFingerprint(TestContext.Current.CancellationToken);

        var actual = LooseImageFile.Encode(fixture.SourcePath, content, TestContext.Current.CancellationToken);

        Assert.Equal(payload, actual.Png);
        Assert.Equal((2, 1), (actual.Width, actual.Height));
        Assert.Equal(transparent, actual.HasTransparency);
        Assert.Equal(soft, actual.HasSoftAlpha);
        AssertSingleRead(content, fixture.SourcePath, payload);
        if (alpha == 255)
        {
            // This delegate deliberately binds the original two-parameter API to retain compatibility coverage.
            Func<string, SourceReadFingerprint?, EncodedTexture> legacyEncode = LooseImageFile.Encode;
            Assert.Equal(payload, legacyEncode(fixture.SourcePath, null).Png);
        }
        AssertFileRetainedAndUnlocked(fixture.SourcePath, payload);
    }

    /// <summary>Pre-cancellation reaches each texture consumer before an exclusively held source can be reopened.</summary>
    /// <param name="route">The direct encoder, texture interface, cache, ASE resolver, or Granny resolver.</param>
    [Theory]
    [InlineData("direct")]
    [InlineData("source")]
    [InlineData("cache")]
    [InlineData("game")]
    [InlineData("granny")]
    public void PreCancellationDoesNotOpenOrModifyTheSource(string route)
    {
        var payload = PngWithMetadata(128);
        using var fixture = new LooseImageThumbnailFixture(payload);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();

        using (var owner = File.Open(fixture.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var failure = Assert.ThrowsAny<OperationCanceledException>(() => Encode(route, fixture, null, cancellation.Token));
            Assert.Equal(cancellation.Token, failure.CancellationToken);
            Assert.Equal(payload.LongLength, owner.Length);
        }

        AssertFileRetainedAndUnlocked(fixture.SourcePath, payload);
    }

    /// <summary>The separately owned fingerprint lifetime can reject a read even while the operation token remains active.</summary>
    [Fact]
    public void CanceledFingerprintDoesNotOpenTheSourceOrRecordAPartialRead()
    {
        var payload = PngWithMetadata(0);
        using var fixture = new LooseImageThumbnailFixture(payload);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var content = new SourceReadFingerprint(cancellation.Token);
        cancellation.Cancel();

        using (var owner = File.Open(fixture.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var failure = Assert.ThrowsAny<OperationCanceledException>(() => LooseImageFile.Encode(
                fixture.SourcePath, content, TestContext.Current.CancellationToken));
            Assert.Equal(cancellation.Token, failure.CancellationToken);
            Assert.Equal(payload.LongLength, owner.Length);
        }

        Assert.Equal(0, content.Count);
        AssertFileRetainedAndUnlocked(fixture.SourcePath, payload);
    }

    /// <summary>Texture normalization keeps the existing complete-animation PNG behavior instead of applying static-preview frame limits.</summary>
    [Fact]
    public void CacheNormalizationPreservesBothGifFrames()
    {
        var payload = CabinetThumbnailImages.Gif();
        using var fixture = new LooseImageThumbnailFixture(payload);
        using var original = Image.Load<Rgba32>(payload);
        Assert.Equal(2, original.Frames.Count);

        var actual = Encode("cache", fixture, null, TestContext.Current.CancellationToken);

        // PNG palette choice and compression may differ; the complete animation must not.
        Assert.Equal((1, 1), (actual.Width, actual.Height));
        Assert.False(actual.HasTransparency);
        Assert.False(actual.HasSoftAlpha);
        using (var normalized = Image.Load<Rgba32>(actual.Png))
        {
            Assert.Equal(2, normalized.Frames.Count);
            Assert.Equal(new Rgba32(255, 0, 0, 255), normalized.Frames[0][0, 0]);
            Assert.Equal(new Rgba32(0, 0, 255, 255), normalized.Frames[1][0, 0]);
            for (var frame = 0; frame < original.Frames.Count; frame++)
                Assert.Equal(original.Frames[frame][0, 0], normalized.Frames[frame][0, 0]);
        }
        AssertFileRetainedAndUnlocked(fixture.SourcePath, payload);
    }

    /// <summary>Both model material resolvers retain exact loose art, alpha facts, and the established same-read fingerprint.</summary>
    /// <param name="route">The ASE or Granny material resolver.</param>
    [Theory]
    [InlineData("game")]
    [InlineData("granny")]
    public void ModelResolversPreserveEncodedArtAndSourceIdentity(string route)
    {
        var payload = PngWithMetadata(128);
        using var fixture = new LooseImageThumbnailFixture(payload);
        using var content = new SourceReadFingerprint(TestContext.Current.CancellationToken);

        var actual = Encode(route, fixture, content, TestContext.Current.CancellationToken);

        Assert.Equal(payload, actual.Png);
        Assert.Equal((2, 1), (actual.Width, actual.Height));
        Assert.True(actual.HasTransparency);
        Assert.True(actual.HasSoftAlpha);
        AssertSingleRead(content, fixture.SourcePath, payload);
        AssertFileRetainedAndUnlocked(fixture.SourcePath, payload);
    }

    /// <summary>Creates tiny RGBA source art with an explicit metadata record whose exact bytes must survive pass-through.</summary>
    /// <param name="alpha">The second pixel's alpha value.</param>
    /// <returns>A complete two-pixel PNG containing authored text metadata.</returns>
    private static byte[] PngWithMetadata(byte alpha)
    {
        using var image = new Image<Rgba32>(2, 1);
        image[0, 0] = new Rgba32(31, 47, 59, 255);
        image[1, 0] = new Rgba32(71, 83, 97, alpha);
        image.Metadata.GetPngMetadata().TextData.Add(new PngTextData("Comment", "Preserve original source metadata", "", ""));
        using var output = new MemoryStream();
        image.SaveAsPng(output);
        return output.ToArray();
    }

    /// <summary>Uses the declared production entry point without replacing its cancellation or source ownership.</summary>
    /// <param name="route">The direct encoder, texture interface, mixed cache, or material resolver.</param>
    /// <param name="fixture">The existing source whose misleading extension must not determine its codec.</param>
    /// <param name="content">Optional exact-read transcript supported by direct encoding and model resolvers.</param>
    /// <param name="token">The operation lifetime passed unchanged to the selected entry point.</param>
    /// <returns>The production encoded texture or the equivalent fields carried by its model texture.</returns>
    private static EncodedTexture Encode(string route, LooseImageThumbnailFixture fixture,
        SourceReadFingerprint? content, CancellationToken token)
    {
        using var cache = route == "cache" ? new TextureSourceCache() : null;
        ITextureSource source = cache is null ? LooseTextureSource.Instance : cache;
        if (route == "direct") return LooseImageFile.Encode(fixture.SourcePath, content, token);
        if (route is "source" or "cache") return source.Encode(fixture.Reference, token);
        var model = route switch
        {
            "game" => new GameTextureLibrary(fixture.Root, content: content,
                cancellationToken: TestContext.Current.CancellationToken).Resolve("renamed.bmp", token),
            "granny" => new GrannyTextureLibrary(fixture.Root, content).Resolve(
                Path.Combine(fixture.Root, "actor.gr2"), "renamed.bmp", allowSiblingFallback: false, token),
            _ => throw new ArgumentOutOfRangeException(nameof(route))
        };
        var texture = Assert.IsType<ModelTexture>(model);
        return new EncodedTexture(texture.PngBytes, texture.Width, texture.Height,
            texture.HasTransparency, texture.HasSoftAlpha);
    }

    /// <summary>Compares the production transcript with one independently recorded full-path read of the original encoded bytes.</summary>
    /// <param name="actual">The production transcript after its source cursor has been closed.</param>
    /// <param name="path">The original source identity.</param>
    /// <param name="payload">The exact bytes supplied to the production decoder.</param>
    private static void AssertSingleRead(SourceReadFingerprint actual, string path, byte[] payload)
    {
        using var expected = new SourceReadFingerprint(TestContext.Current.CancellationToken);
        expected.Record(Path.GetFullPath(path), payload);
        Assert.Equal(1, actual.Count);
        Assert.Equal(Assert.IsType<byte[]>(expected.Complete()), Assert.IsType<byte[]>(actual.Complete()));
    }

    /// <summary>Verifies that terminal encoding leaves the caller's file unchanged and free of retained read handles.</summary>
    /// <param name="path">The fixture-owned input path.</param>
    /// <param name="expected">The complete original encoded image.</param>
    private static void AssertFileRetainedAndUnlocked(string path, byte[] expected)
    {
        using var source = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(expected.LongLength, source.Length);
        var actual = new byte[expected.Length];
        source.ReadExactly(actual);
        Assert.Equal(expected, actual);
    }
}
