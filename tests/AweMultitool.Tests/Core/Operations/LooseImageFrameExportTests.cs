// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks that both loose-image export entry points publish the shared decoder's static first-frame pixels.</summary>
public sealed class LooseImageFrameExportTests
{
    /// <summary>Malformed later GIF content cannot prevent exporting the first frame through either production entry point.</summary>
    /// <param name="direct">Whether to exercise the synchronous loose endpoint instead of the registered operation.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LaterAnimationFailureDoesNotPreventStaticPngExport(bool direct)
    {
        var payload = CabinetThumbnailImages.Gif();
        payload[39] = 0;
        using var fixture = new LooseImageThumbnailFixture(payload);
        using var cache = new TextureSourceCache();
        var output = Path.Combine(fixture.Root, "output");
        string destination;

        if (direct)
        {
            var pixels = TextureExportOperation.ExecuteLoose(fixture.SourcePath, "portrait", output,
                TestContext.Current.CancellationToken);
            Assert.Equal((1, 1, 32), (pixels.Width, pixels.Height, pixels.Depth));
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, pixels.Rgba);
            destination = Path.Combine(output, "portrait.png");
        }
        else
        {
            var reference = fixture.Reference with { Name = "portrait", RelativeDirectory = "ui" };
            var request = new TextureExportRequest(reference, output, cache,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase), SkipExpectedFailures: false);
            Assert.True(await new TextureExportOperation().ExecuteAsync(request, TestContext.Current.CancellationToken));
            destination = Path.Combine(output, "loose", "ui", "portrait.png");
        }

        using (var exported = await Image.LoadAsync<Rgba32>(destination, TestContext.Current.CancellationToken))
        {
            Assert.Equal((1, 1, 1), (exported.Width, exported.Height, exported.Frames.Count));
            Assert.Equal(new Rgba32(255, 0, 0, 255), exported[0, 0]);
        }
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories)));
        AssertSourceUnchanged(fixture.SourcePath, payload);
    }

    /// <summary>Neither export endpoint reopens a locked source, reserves a name, or creates output after pre-cancellation.</summary>
    /// <param name="direct">Whether to invoke the synchronous endpoint or the registered operation.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreCanceledLooseExportDoesNotOpenSourceOrPublish(bool direct)
    {
        var payload = CabinetThumbnailImages.Gif();
        using var fixture = new LooseImageThumbnailFixture(payload);
        using var cache = new TextureSourceCache();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        var output = Path.Combine(fixture.Root, "output");
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using (var owner = File.Open(fixture.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var failure = direct
                ? Assert.ThrowsAny<OperationCanceledException>(() => TextureExportOperation.ExecuteLoose(
                    fixture.SourcePath, "portrait", output, cancellation.Token))
                : await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new TextureExportOperation().ExecuteAsync(
                    new TextureExportRequest(fixture.Reference, output, cache, taken), cancellation.Token));
            Assert.Equal(cancellation.Token, failure.CancellationToken);
            Assert.Equal(payload.LongLength, owner.Length);
        }

        Assert.Empty(taken);
        Assert.False(Directory.Exists(output));
        AssertSourceUnchanged(fixture.SourcePath, payload);
    }

    /// <summary>Verifies that the export leaves its caller's input unchanged and closes every loose-image read cursor.</summary>
    /// <param name="path">The exact source file retained by the fixture.</param>
    /// <param name="expected">The complete original encoded input.</param>
    private static void AssertSourceUnchanged(string path, byte[] expected)
    {
        using var source = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(expected.LongLength, source.Length);
        var actual = new byte[expected.Length];
        source.ReadExactly(actual);
        Assert.Equal(expected, actual);
    }
}
