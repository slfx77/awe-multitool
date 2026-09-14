using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Canvas;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks the production texture adapter's retained pixels, output layout, naming and existing failure policy.</summary>
public sealed class TextureExportOperationTests
{
    /// <summary>Selected preview pixels export without reopening a missing container and retain exact alpha/color bytes.</summary>
    [Fact]
    public async Task PreparedSelectionUsesCapturedPixelsWithoutReopeningSource()
    {
        using var fixture = new OmtThumbnailFixture();
        var image = fixture.Source.Decode(fixture.Reference);
        var reference = fixture.Reference with { Name = "face" };
        var root = Path.Combine(fixture.Root, "output");
        Assert.False(File.Exists(reference.SourcePath));
        var request = new TextureExportRequest(reference, root, new TextureSourceCache(),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase), image);

        var written = await new TextureExportOperation().ExecuteAsync(request, TestContext.Current.CancellationToken);

        Assert.True(written);
        AssertPixels(Path.Combine(root, "source", "face.png"), image);
        Assert.False(File.Exists(reference.SourcePath));
    }

    /// <summary>Recovered captures retain their container and recovered subdirectory even when no source file remains.</summary>
    [Fact]
    public async Task RecoveredSelectionPreservesItsOutputSubdirectory()
    {
        using var fixture = new OmtThumbnailFixture();
        var image = fixture.Source.Decode(fixture.Reference);
        var reference = fixture.Reference with { Name = "recovered-face", Origin = CanvasOrigin.Recovered };
        var root = Path.Combine(fixture.Root, "output");
        var request = new TextureExportRequest(reference, root, new TextureSourceCache(),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase), image);

        Assert.True(await new TextureExportOperation().ExecuteAsync(request, TestContext.Current.CancellationToken));

        AssertPixels(Path.Combine(root, "source", "recovered", "recovered-face.png"), image);
        Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    /// <summary>Two loose sources with the same stem keep the first name and the later extension in their relative folder.</summary>
    [Fact]
    public async Task LooseCollisionRetainsBothImagesInOriginalOrder()
    {
        using var fixture = new OmtThumbnailFixture();
        var sourceA = Path.Combine(fixture.Root, "face.tga");
        var sourceB = Path.Combine(fixture.Root, "face.png");
        var imageA = WriteTga(sourceA);
        var imageB = fixture.Source.Decode(fixture.Reference);
        using (var encoded = Image.LoadPixelData<Rgba32>(imageB.Rgba, imageB.Width, imageB.Height))
            await encoded.SaveAsPngAsync(sourceB, TestContext.Current.CancellationToken);
        var root = Path.Combine(fixture.Root, "output");
        var cache = new TextureSourceCache();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var first = new TextureExportRequest(Loose(sourceA, "portraits"), root, cache, taken);
        var second = new TextureExportRequest(Loose(sourceB, "portraits"), root, cache, taken);
        await using var job = new OwnedSequentialJob<TextureExportRequest, bool>(new TextureExportOperation());

        var result = await job.RunAsync(new SequentialOperationRequest<TextureExportRequest, bool>([first, second]),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Equal(2, result.Results.Count);
        Assert.All(result.Results, item => Assert.True(item.Result));
        AssertPixels(Path.Combine(root, "loose", "portraits", "face.png"), imageA);
        AssertPixels(Path.Combine(root, "loose", "portraits", "face.png.png"), imageB);
        Assert.Equal(2, Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>A malformed loose image stays a false result and cannot suppress the following successful original pixels.</summary>
    [Fact]
    public async Task MalformedImageDoesNotDiscardFollowingSuccess()
    {
        using var fixture = new OmtThumbnailFixture();
        var bad = Path.Combine(fixture.Root, "bad.tga");
        await File.WriteAllBytesAsync(bad, new byte[] { 1, 2, 3 }, TestContext.Current.CancellationToken);
        var good = Path.Combine(fixture.Root, "good.tga");
        var expected = WriteTga(good);
        var root = Path.Combine(fixture.Root, "output");
        var cache = new TextureSourceCache();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var request = new SequentialOperationRequest<TextureExportRequest, bool>(
            [new(Loose(bad), root, cache, taken), new(Loose(good), root, cache, taken)]);
        await using var job = new OwnedSequentialJob<TextureExportRequest, bool>(new TextureExportOperation());

        var result = await job.RunAsync(request, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Equal(2, result.Results.Count);
        Assert.False(result.Results[0].Result);
        Assert.True(result.Results[1].Result);
        AssertPixels(Path.Combine(root, "loose", "good.png"), expected);
        Assert.False(File.Exists(Path.Combine(root, "loose", "bad.png")));
        Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    /// <summary>Prepared-image write failures remain exceptions, while the original batch adapter classifies the same I/O error as false.</summary>
    [Fact]
    public async Task PreparedAndDecodedRequestsRetainTheirDifferentFailurePolicy()
    {
        using var fixture = new OmtThumbnailFixture();
        var source = Path.Combine(fixture.Root, "face.tga");
        var image = WriteTga(source);
        var root = Path.Combine(fixture.Root, "output-file");
        await File.WriteAllTextAsync(root, "existing file", TestContext.Current.CancellationToken);
        var request = new TextureExportRequest(Loose(source), root, new TextureSourceCache(),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var operation = new TextureExportOperation();

        Assert.False(await operation.ExecuteAsync(request, TestContext.Current.CancellationToken));
        await Assert.ThrowsAnyAsync<IOException>(() => operation.ExecuteAsync(request with { PreparedImage = image },
            TestContext.Current.CancellationToken));

        Assert.Equal("existing file", await File.ReadAllTextAsync(root, TestContext.Current.CancellationToken));
    }

    /// <summary>Pre-canceling a prepared image prevents destination creation and retains the exact job token.</summary>
    [Fact]
    public async Task PreCanceledPreparedImageDoesNotCreateOutput()
    {
        using var fixture = new OmtThumbnailFixture();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        var root = Path.Combine(fixture.Root, "output");
        var request = new TextureExportRequest(fixture.Reference with { Name = "face" }, root,
            new TextureSourceCache(), new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            fixture.Source.Decode(fixture.Reference));

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new TextureExportOperation().ExecuteAsync(request, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.False(Directory.Exists(root));
    }

    /// <summary>Constructs one original loose occurrence without querying the browser or changing its display stem.</summary>
    /// <param name="path">The independently owned fixture source path.</param>
    /// <param name="relativeDirectory">The original folder below the input root.</param>
    /// <returns>A captured reference for the real loose image decoder.</returns>
    private static CanvasRef Loose(string path, string relativeDirectory = "") => new()
    {
        Origin = CanvasOrigin.LooseFile, SourcePath = path,
        Name = Path.GetFileNameWithoutExtension(path), RelativeDirectory = relativeDirectory
    };

    /// <summary>Writes a two-pixel top-origin RGBA Targa with transparent red and half-transparent blue.</summary>
    /// <param name="path">The fixture-owned source path.</param>
    /// <returns>The original RGBA values, independent of the production decoder.</returns>
    private static CanvasImage WriteTga(string path)
    {
        byte[] bytes = new byte[26];
        bytes[2] = 2;
        bytes[12] = 2;
        bytes[14] = 1;
        bytes[16] = 32;
        bytes[17] = 0x28;
        bytes[20] = 255;
        bytes[22] = 255;
        bytes[25] = 128;
        File.WriteAllBytes(path, bytes);
        return new CanvasImage(2, 1, 32, [255, 0, 0, 0, 0, 0, 255, 128]);
    }

    /// <summary>Decodes the committed PNG and compares every RGBA byte, including color under transparency.</summary>
    /// <param name="path">The exact expected output path.</param>
    /// <param name="expected">The independently supplied original pixels and dimensions.</param>
    private static void AssertPixels(string path, CanvasImage expected)
    {
        using var actual = Image.Load<Rgba32>(path);
        Assert.Equal(expected.Width, actual.Width);
        Assert.Equal(expected.Height, actual.Height);
        var pixels = new byte[expected.Rgba.Length];
        actual.CopyPixelDataTo(pixels);
        Assert.Equal(expected.Rgba, pixels);
    }
}
