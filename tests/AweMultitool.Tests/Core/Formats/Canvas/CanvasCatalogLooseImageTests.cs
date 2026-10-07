// SPDX-License-Identifier: 0BSD
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Tests.CLI;
using AweMultitool.Tests.Core.Browsing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Tests.Core.Formats.Canvas;

/// <summary>Checks supported loose-image discovery, real frame preview and unchanged material selection.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class CanvasCatalogLooseImageTests
{
    /// <summary>Catalog-discovered GIF and APNG references reach existing frame preview with their original paths and pixels.</summary>
    /// <param name="extension">A supported extension, including case variants.</param>
    [Theory]
    [InlineData(".gif")]
    [InlineData(".GIF")]
    [InlineData(".apng")]
    [InlineData(".APNG")]
    public void CatalogReferencesExposeSupportedFrames(string extension)
    {
        var gif = extension.Equals(".gif", StringComparison.OrdinalIgnoreCase);
        var bytes = gif ? CabinetThumbnailImages.Gif() : Apng();
        using var fixture = new LooseImageThumbnailFixture(bytes);
        var input = Path.Combine(fixture.Root, "input");
        Directory.CreateDirectory(Path.Combine(input, "png"));
        var directory = Path.Combine(input, "Art", "Portraits");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "animation" + extension);
        File.WriteAllBytes(path, bytes);
        File.WriteAllBytes(Path.Combine(input, "unrelated.bin"), bytes);
        var skipped = Path.Combine(input, "DIRECTX");
        Directory.CreateDirectory(skipped);
        File.WriteAllBytes(Path.Combine(skipped, "installer" + extension), bytes);
        var token = TestContext.Current.CancellationToken;

        var source = Assert.Single(CanvasCatalog.Scan(input, token));
        var reference = Assert.Single(source.Live);

        Assert.True(source.IsLooseFiles);
        Assert.Equal(CanvasOrigin.LooseFile, reference.Origin);
        Assert.Equal(path, reference.SourcePath);
        Assert.Equal("animation", reference.Name);
        Assert.Equal(Path.Combine("Art", "Portraits"), reference.RelativeDirectory);
        Assert.Equal(bytes.Length, reference.Length);
        Assert.NotNull(reference.Info);
        Assert.Equal((1, 1), (reference.Info.Width, reference.Info.Height));
        Assert.Null(reference.Info.Omt);
        var first = TexturePreviewPreparation.Read(LooseTextureSource.Instance, reference, 0, token);
        var second = TexturePreviewPreparation.Read(LooseTextureSource.Instance, reference, 0, 1, token);
        Assert.Equal(2, Assert.IsType<ImageFrameInspection>(first.Frames).FrameCount);
        Assert.Equal<byte>(gif ? [255, 0, 0, 255] : [0, 255, 0, 255], first.Image.Rgba);
        Assert.Equal<byte>([0, 0, 255, 255], second.Image.Rgba);
        Assert.Equal(bytes, File.ReadAllBytes(path));
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(bytes.LongLength, exclusive.Length);
    }

    /// <summary>New image formats cannot displace a material's PNG or remove any existing companion candidate.</summary>
    [Fact]
    public void SupportedImagesPreserveMaterialCoverageAndPrecedence()
    {
        var png = CabinetThumbnailImages.Png();
        using var fixture = new LooseImageThumbnailFixture(png);
        var input = Path.Combine(fixture.Root, "input");
        var priority = Path.Combine(input, "png");
        Directory.CreateDirectory(priority);
        var preferred = Path.Combine(priority, "shared.png");
        File.WriteAllBytes(preferred, png);
        var apng = Path.Combine(priority, "shared.apng");
        var gif = Path.Combine(priority, "shared.gif");
        File.WriteAllBytes(apng, Apng());
        File.WriteAllBytes(gif, CabinetThumbnailImages.Gif());
        string[] rootExtensions = [".bmp", ".dds", ".jpeg", ".jpg", ".png", ".sba", ".sbg", ".tga"];
        var rootCandidates = rootExtensions.Select(extension => Path.Combine(input, "shared" + extension)).ToArray();
        foreach (var path in rootCandidates) File.WriteAllBytes(path, png);
        string[] expected = [preferred, .. rootCandidates];
        var token = TestContext.Current.CancellationToken;

        Assert.Equal(expected, LooseImageIndex.Enumerate(input, token));
        Assert.Equal(expected, LooseImageIndex.CandidatesByStem(input, token)["SHARED"]);
        Assert.Equal(preferred, LooseImageIndex.ByStem(input, token)["shared"]);
        Assert.Equal([apng, gif, .. expected], LooseImageIndex.EnumerateSupportedImages(input, token));
        var texture = new GrannyTextureLibrary(input).Resolve(Path.Combine(input, "model.GR2"),
            "shared.bmp", false, token);
        Assert.NotNull(texture);
        Assert.Equal((2, 1), (texture.Width, texture.Height));
    }

    /// <summary>The existing canvas CLI discovers both formats and exports their first frames with its original collision names.</summary>
    [Fact]
    public void CanvasCliExportsBothFormatsThroughTheExistingOperation()
    {
        using var fixture = new LooseImageThumbnailFixture(CabinetThumbnailImages.Gif());
        var input = Path.Combine(fixture.Root, "input");
        var nested = Path.Combine(input, "portraits");
        Directory.CreateDirectory(nested);
        var apng = Apng();
        var gif = CabinetThumbnailImages.Gif();
        var apngPath = Path.Combine(nested, "animation.apng");
        var gifPath = Path.Combine(nested, "animation.gif");
        File.WriteAllBytes(apngPath, apng);
        File.WriteAllBytes(gifPath, gif);
        var output = Path.Combine(fixture.Root, "output");

        var exitCode = CanvasCommand.Execute(input, output, false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(0, exitCode);
        var directory = Path.Combine(output, "loose", "portraits");
        Assert.Equal(2, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        AssertPixel(Path.Combine(directory, "animation.png"), new Rgba32(0, 255, 0, 255));
        AssertPixel(Path.Combine(directory, "animation.gif.png"), new Rgba32(255, 0, 0, 255));
        Assert.Equal(apng, File.ReadAllBytes(apngPath));
        Assert.Equal(gif, File.ReadAllBytes(gifPath));
    }

    /// <summary>The added enumeration propagates the caller's cancellation instead of yielding a supported image.</summary>
    [Fact]
    public void SupportedImageEnumerationPreservesCancellation()
    {
        using var fixture = new LooseImageThumbnailFixture(CabinetThumbnailImages.Gif());
        File.WriteAllBytes(Path.Combine(fixture.Root, "animation.gif"), CabinetThumbnailImages.Gif());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var failure = Assert.ThrowsAny<OperationCanceledException>(() =>
            LooseImageIndex.EnumerateSupportedImages(fixture.Root, cancellation.Token).ToArray());

        Assert.Equal(cancellation.Token, failure.CancellationToken);
    }

    /// <summary>Encodes a genuine one-pixel APNG with a green first frame and blue second frame.</summary>
    /// <returns>Two source-blended frames, with the default image included in the animation.</returns>
    private static byte[] Apng()
    {
        using var first = new Image<Rgba32>(1, 1, new Rgba32(0, 255, 0, 255));
        using var second = new Image<Rgba32>(1, 1, new Rgba32(0, 0, 255, 255));
        first.Frames.AddFrame(second.Frames.RootFrame);
        first.Metadata.GetPngMetadata().AnimateRootFrame = true;
        foreach (var frame in first.Frames) frame.Metadata.GetPngMetadata().BlendMethod = PngBlendMethod.Source;
        using var output = new MemoryStream();
        first.SaveAsPng(output);
        return output.ToArray();
    }

    /// <summary>Checks an actual CLI output's static first-frame pixel rather than merely checking file existence.</summary>
    /// <param name="path">The exact output path expected from existing name planning.</param>
    /// <param name="expected">The independently authored first-frame color.</param>
    private static void AssertPixel(string path, Rgba32 expected)
    {
        using var image = Image.Load<Rgba32>(path);
        Assert.Equal((1, 1, 1), (image.Width, image.Height, image.Frames.Count));
        Assert.Equal(expected, image[0, 0]);
    }
}
