// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Tests.Core.Formats.Canvas;

/// <summary>Checks bounded ordinary-image frame choices through the actual texture preparation adapter.</summary>
public sealed class TextureFramePreviewTests
{
    /// <summary>Already admitted PNG files expose exact independent frames without changing the source or mip choices.</summary>
    /// <param name="animateRoot">Whether the default PNG image is part of the authored animation.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnimatedPngExposesStoredFrames(bool animateRoot)
    {
        var bytes = Animation(animateRoot);
        using var fixture = new LooseImageThumbnailFixture(bytes);
        var path = Path.Combine(fixture.Root, "animation.png");
        File.Move(fixture.SourcePath, path);
        var reference = fixture.Reference with { SourcePath = path, Name = "animation" };
        var token = TestContext.Current.CancellationToken;

        var first = TexturePreviewPreparation.Read(LooseTextureSource.Instance, reference, 0, token);
        var second = TexturePreviewPreparation.Read(LooseTextureSource.Instance, reference, 0, 1, token);

        Assert.Equal((2, 1, 32), (first.Image.Width, first.Image.Height, first.Image.Depth));
        Assert.Equal((0, 0), (first.Level, first.FrameIndex));
        Assert.Equal((0, 1), (second.Level, second.FrameIndex));
        var frames = Assert.IsType<ImageFrameInspection>(first.Frames);
        Assert.Equal((2, 1, 2), (frames.Width, frames.Height, frames.FrameCount));
        Assert.True(frames.IsComplete);
        Assert.Null(first.Mips);
        Assert.Null(first.MipDiagnostic);
        Assert.Null(first.FrameDiagnostic);
        Assert.Null(second.FrameDiagnostic);
        Assert.NotSame(first.Image.Rgba, second.Image.Rgba);
        Assert.Equal<byte>([0, 255, 0, 255, 255, 0, 0, 128], first.Image.Rgba);
        Assert.Equal<byte>([0, 0, 255, 255, 0, 0, 255, 255], second.Image.Rgba);
        AssertSourceUnchangedAndClosed(path, bytes);
        File.Delete(path);
        Array.Clear(bytes);
        Assert.Equal<byte>([0, 255, 0, 255, 255, 0, 0, 128], first.Image.Rgba);
        Assert.Equal<byte>([0, 0, 255, 255, 0, 0, 255, 255], second.Image.Rgba);
    }

    /// <summary>Malformed later data reports unavailable choices while retaining the established first-frame image.</summary>
    [Fact]
    public void LaterDamageDoesNotInvalidateFirstFrame()
    {
        byte[] bytes = [.. CabinetThumbnailImages.Gif().AsSpan(0, 34), 44, 0, 0];
        using var fixture = new LooseImageThumbnailFixture(bytes);
        var token = TestContext.Current.CancellationToken;

        var first = TexturePreviewPreparation.Read(LooseTextureSource.Instance, fixture.Reference, 0, token);

        Assert.Equal<byte>([255, 0, 0, 255], first.Image.Rgba);
        Assert.Null(first.Frames);
        Assert.False(string.IsNullOrWhiteSpace(first.FrameDiagnostic));
        Assert.Throws<EndOfStreamException>(() => TexturePreviewPreparation.Read(
            LooseTextureSource.Instance, fixture.Reference, 0, 1, token));
        AssertSourceUnchangedAndClosed(fixture.SourcePath, bytes);
    }

    /// <summary>Frame-count and aggregate limits affect discovery and replay without rejecting a usable first frame.</summary>
    /// <param name="maximumFrames">The selected metadata frame ceiling.</param>
    /// <param name="maximumBytes">The admitted prefix, scratch and returned-pixel budget.</param>
    /// <param name="expectedCount">The independently expected admitted frame count.</param>
    /// <param name="status">The expected limiting policy.</param>
    [Theory]
    [InlineData(1, 32L, 1, ImageFrameInspectionStatus.FrameLimit)]
    [InlineData(2, 24L, 1, ImageFrameInspectionStatus.MemoryLimit)]
    [InlineData(2, 8L, 0, ImageFrameInspectionStatus.MemoryLimit)]
    public void SelectionLimitsPreserveExistingFirstFrame(int maximumFrames, long maximumBytes,
        int expectedCount, ImageFrameInspectionStatus status)
    {
        var bytes = Animation(animateRoot: true);
        using var fixture = new LooseImageThumbnailFixture(bytes);
        var policy = new ImageFramePolicy(2, 2, maximumFrames, maximumBytes);
        var token = TestContext.Current.CancellationToken;

        var first = TexturePreviewPreparation.Read(LooseTextureSource.Instance, fixture.Reference, 0, 0, policy, token);

        Assert.Equal<byte>([0, 255, 0, 255, 255, 0, 0, 128], first.Image.Rgba);
        var frames = Assert.IsType<ImageFrameInspection>(first.Frames);
        Assert.Equal(expectedCount, frames.FrameCount);
        Assert.Equal(status, frames.Status);
        Assert.False(frames.IsComplete);
        Assert.False(string.IsNullOrWhiteSpace(first.FrameDiagnostic));
        if (maximumFrames == 1)
            Assert.Throws<ArgumentOutOfRangeException>(() => TexturePreviewPreparation.Read(
                LooseTextureSource.Instance, fixture.Reference, 0, 1, policy, token));
        else
            Assert.Throws<NotSupportedException>(() => TexturePreviewPreparation.Read(
                LooseTextureSource.Instance, fixture.Reference, 0, 1, policy, token));
        AssertSourceUnchangedAndClosed(fixture.SourcePath, bytes);
    }

    /// <summary>A source already viewable at full resolution is not rejected when the selector's canvas policy is tighter.</summary>
    [Fact]
    public void SelectorCanvasLimitDoesNotNarrowFirstFrameAdmission()
    {
        using var fixture = new LooseImageThumbnailFixture(Animation(animateRoot: true));
        var policy = new ImageFramePolicy(1, 1, 2, 32);
        var first = TexturePreviewPreparation.Read(LooseTextureSource.Instance, fixture.Reference,
            0, 0, policy, TestContext.Current.CancellationToken);

        Assert.Equal((2, 1), (first.Image.Width, first.Image.Height));
        var frames = Assert.IsType<ImageFrameInspection>(first.Frames);
        Assert.Equal(0, frames.FrameCount);
        Assert.Equal(ImageFrameInspectionStatus.UnsupportedLayout, frames.Status);
        Assert.NotNull(first.FrameDiagnostic);
    }

    /// <summary>Static sources expose one frame, and absent or negative requests never manufacture image data.</summary>
    [Fact]
    public void StaticImagesRejectAbsentFramesAndMips()
    {
        using var fixture = new LooseImageThumbnailFixture(CabinetThumbnailImages.Png());
        var token = TestContext.Current.CancellationToken;
        var first = TexturePreviewPreparation.Read(LooseTextureSource.Instance, fixture.Reference, 0, token);
        Assert.Equal(1, Assert.IsType<ImageFrameInspection>(first.Frames).FrameCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => TexturePreviewPreparation.Read(
            LooseTextureSource.Instance, fixture.Reference, 0, 1, token));
        Assert.Throws<ArgumentOutOfRangeException>(() => TexturePreviewPreparation.Read(
            LooseTextureSource.Instance, fixture.Reference, 0, -1, token));
        Assert.Throws<NotSupportedException>(() => TexturePreviewPreparation.Read(
            LooseTextureSource.Instance, fixture.Reference, 1, 0, token));
    }

    /// <summary>DDS and OMT keep their native interpretation and explicitly reject ordinary-frame selection.</summary>
    [Fact]
    public void DdsAndOmtDoNotAcquireOrdinaryFrames()
    {
        using var dds = new LooseImageThumbnailFixture(CabinetThumbnailImages.Dds());
        using var omt = new OmtThumbnailFixture();
        var token = TestContext.Current.CancellationToken;
        var top = TexturePreviewPreparation.Read(LooseTextureSource.Instance, dds.Reference, 0, token);
        var canvas = TexturePreviewPreparation.Read(omt.Source, omt.Reference, 0, token);

        Assert.Null(top.Frames);
        Assert.Null(top.FrameDiagnostic);
        Assert.Null(canvas.Frames);
        Assert.Null(canvas.FrameDiagnostic);
        Assert.Throws<NotSupportedException>(() => TexturePreviewPreparation.Read(
            LooseTextureSource.Instance, dds.Reference, 0, 1, token));
        Assert.Throws<NotSupportedException>(() => TexturePreviewPreparation.Read(omt.Source, omt.Reference, 0, 1, token));
    }

    /// <summary>Cancellation wins before source opening and cannot be mistaken for a nonfatal census failure.</summary>
    /// <param name="frameIndex">The original first frame or a later selected frame.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void CancellationRetainsItsTokenAndDoesNotOpenTheFile(int frameIndex)
    {
        var bytes = Animation(animateRoot: true);
        using var fixture = new LooseImageThumbnailFixture(bytes);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();
        using (var owner = File.Open(fixture.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var error = Assert.ThrowsAny<OperationCanceledException>(() => TexturePreviewPreparation.Read(
                LooseTextureSource.Instance, fixture.Reference, 0, frameIndex, cancellation.Token));
            Assert.Equal(cancellation.Token, error.CancellationToken);
            Assert.Equal(bytes.LongLength, owner.Length);
        }
        AssertSourceUnchangedAndClosed(fixture.SourcePath, bytes);
    }

    /// <summary>Inspecting a later frame leaves the existing registered texture export at its original static first frame.</summary>
    [Fact]
    public async Task LaterFramePreviewDoesNotChangeExportBaseline()
    {
        var bytes = Animation(animateRoot: true);
        using var fixture = new LooseImageThumbnailFixture(bytes);
        var token = TestContext.Current.CancellationToken;
        var preview = TexturePreviewPreparation.Read(LooseTextureSource.Instance, fixture.Reference, 0, 1, token);
        Assert.Equal<byte>([0, 0, 255, 255, 0, 0, 255, 255], preview.Image.Rgba);
        using var source = new TextureSourceCache();
        var output = Path.Combine(fixture.Root, "output");
        var request = new TextureExportRequest(fixture.Reference, output, source,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase), SkipExpectedFailures: false);

        Assert.True(await new TextureExportOperation().ExecuteAsync(request, token));

        var path = Assert.Single(Directory.GetFiles(output, "*.png", SearchOption.AllDirectories));
        using var exported = File.OpenRead(path);
        var pixels = ImageFrameDecoder.Decode(exported, 2, 2, token);
        Assert.Equal<byte>([0, 255, 0, 255, 255, 0, 0, 128], pixels.Pixels.ToArray());
        var frames = ImageFrameDecoder.InspectFrames(exported, new ImageFramePolicy(2, 2, 2, 32), token);
        Assert.True(frames.IsComplete);
        Assert.Equal(1, frames.FrameCount);
        AssertSourceUnchangedAndClosed(fixture.SourcePath, bytes);
    }

    /// <summary>Encodes independently specified first and later pixels as a genuine APNG with source blending.</summary>
    /// <param name="animateRoot">Whether the original default image belongs to the animation sequence.</param>
    /// <returns>Two stored 2×1 RGBA images with no inherited palette or source metadata.</returns>
    private static byte[] Animation(bool animateRoot)
    {
        using var image = new Image<Rgba32>(2, 1);
        image[0, 0] = new Rgba32(0, 255, 0, 255);
        image[1, 0] = new Rgba32(255, 0, 0, 128);
        using var later = new Image<Rgba32>(2, 1, new Rgba32(0, 0, 255, 255));
        image.Frames.AddFrame(later.Frames.RootFrame);
        image.Metadata.GetPngMetadata().AnimateRootFrame = animateRoot;
        foreach (var frame in image.Frames) frame.Metadata.GetPngMetadata().BlendMethod = PngBlendMethod.Source;
        using var output = new MemoryStream();
        image.SaveAsPng(output);
        return output.ToArray();
    }

    /// <summary>Confirms that every preparation released its cursor and left the exact encoded source unchanged.</summary>
    /// <param name="path">The fixture-owned encoded file.</param>
    /// <param name="expected">Its original bytes.</param>
    private static void AssertSourceUnchangedAndClosed(string path, byte[] expected)
    {
        using var input = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(expected.LongLength, input.Length);
        var actual = new byte[expected.Length];
        input.ReadExactly(actual);
        Assert.Equal(expected, actual);
    }
}
