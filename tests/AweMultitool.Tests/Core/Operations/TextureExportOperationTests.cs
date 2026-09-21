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
    /// <summary>The shared job retires the actual source cache before returning its terminal result.</summary>
    /// <returns>Completion after export pixels and independent exclusive source access are verified.</returns>
    [Fact]
    public async Task JobRetiresOwnedCacheBeforePublishingCompletion()
    {
        using var fixture = new OmtThumbnailFixture();
        await File.WriteAllBytesAsync(fixture.Source.Path, fixture.Container, TestContext.Current.CancellationToken);
        await using var cache = new TextureSourceCache();
        var reference = fixture.Reference with { Name = "face" };
        var output = Path.Combine(fixture.Root, "output");
        var request = new TextureExportRequest(reference, output, cache, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        await using var job = new OwnedSequentialJob<TextureExportRequest, bool>(new TextureExportOperation());

        var result = await job.RunAsync(new SequentialOperationRequest<TextureExportRequest, bool>([request]),
            inputOwner: cache, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.True(Assert.Single(result.Results).Result);
        AssertPixels(Path.Combine(output, "source", "face.png"), fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken));
        Assert.Throws<ObjectDisposedException>(() => cache.Decode(reference, TestContext.Current.CancellationToken));
        using var exclusive = File.Open(reference.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(fixture.Container.Length, exclusive.Length);
    }

    /// <summary>Selected preview pixels export without reopening a missing container and retain exact alpha/color bytes.</summary>
    [Fact]
    public async Task PreparedSelectionUsesCapturedPixelsWithoutReopeningSource()
    {
        using var fixture = new OmtThumbnailFixture();
        using var cache = new TextureSourceCache();
        var image = fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken);
        var reference = fixture.Reference with { Name = "face" };
        var root = Path.Combine(fixture.Root, "output");
        Assert.False(File.Exists(reference.SourcePath));
        var request = new TextureExportRequest(reference, root, cache,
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
        using var cache = new TextureSourceCache();
        var image = fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken);
        var reference = fixture.Reference with { Name = "recovered-face", Origin = CanvasOrigin.Recovered };
        var root = Path.Combine(fixture.Root, "output");
        var request = new TextureExportRequest(reference, root, cache,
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
        using var cache = new TextureSourceCache();
        var sourceA = Path.Combine(fixture.Root, "face.tga");
        var sourceB = Path.Combine(fixture.Root, "face.png");
        var imageA = WriteTga(sourceA);
        var imageB = fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken);
        using (var encoded = Image.LoadPixelData<Rgba32>(imageB.Rgba, imageB.Width, imageB.Height))
            await encoded.SaveAsPngAsync(sourceB, TestContext.Current.CancellationToken);
        var root = Path.Combine(fixture.Root, "output");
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
        using var cache = new TextureSourceCache();
        var bad = Path.Combine(fixture.Root, "bad.tga");
        await File.WriteAllBytesAsync(bad, new byte[] { 1, 2, 3 }, TestContext.Current.CancellationToken);
        var good = Path.Combine(fixture.Root, "good.tga");
        var expected = WriteTga(good);
        var root = Path.Combine(fixture.Root, "output");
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
        using var cache = new TextureSourceCache();
        var source = Path.Combine(fixture.Root, "face.tga");
        var image = WriteTga(source);
        var root = Path.Combine(fixture.Root, "output-file");
        await File.WriteAllTextAsync(root, "existing file", TestContext.Current.CancellationToken);
        var request = new TextureExportRequest(Loose(source), root, cache,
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
        using var cache = new TextureSourceCache();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        var root = Path.Combine(fixture.Root, "output");
        var request = new TextureExportRequest(fixture.Reference with { Name = "face" }, root,
            cache, new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken));

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new TextureExportOperation().ExecuteAsync(request, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.False(Directory.Exists(root));
    }

    /// <summary>Container occurrences sharing a name still replace their output in the selected order.</summary>
    /// <returns>Completion after both occurrences publish through the retained file-handle cache.</returns>
    [Fact]
    public async Task ContainerNameCollisionRetainsLastSuccessfulPixels()
    {
        using var fixture = new OmtThumbnailFixture();
        using var cache = new TextureSourceCache();
        var secondPayload = fixture.Payload.ToArray();
        secondPayload[^1] ^= 255;
        var container = new byte[256];
        fixture.Payload.CopyTo(container, fixture.Reference.Offset);
        secondPayload.CopyTo(container, 128);
        await File.WriteAllBytesAsync(fixture.Source.Path, container, TestContext.Current.CancellationToken);
        var first = fixture.Reference with { Name = "face" };
        var second = first with { Offset = 128 };
        var expected = OmCvDecoder.Decode(secondPayload);
        var root = Path.Combine(fixture.Root, "output");
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var job = new OwnedSequentialJob<TextureExportRequest, bool>(new TextureExportOperation());
        var request = new SequentialOperationRequest<TextureExportRequest, bool>(
            [new(first, root, cache, taken), new(second, root, cache, taken)]);

        var result = await job.RunAsync(request, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Equal(2, result.Results.Count);
        Assert.All(result.Results, item => Assert.True(item.Result));
        AssertPixels(Path.Combine(root, "source", "face.png"), expected);
        Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    /// <summary>Cancellation of an undecoded occurrence retains an existing destination without reserving its output name.</summary>
    /// <returns>Completion after observing the original cancellation token and untouched batch state.</returns>
    [Fact]
    public async Task PreCanceledDecodePreservesOutputAndCollisionReservations()
    {
        using var fixture = new OmtThumbnailFixture();
        using var cache = new TextureSourceCache();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var reference = fixture.Reference with { Name = "face" };
        var root = Path.Combine(fixture.Root, "output");
        var directory = Path.Combine(root, "source");
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, "face.png");
        byte[] previous = [1, 2, 3];
        await File.WriteAllBytesAsync(destination, previous, TestContext.Current.CancellationToken);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var request = new TextureExportRequest(reference, root, cache, taken);
        await cancellation.CancelAsync();

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new TextureExportOperation().ExecuteAsync(request, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(previous, await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken));
        Assert.Empty(taken);
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories)));
    }

    /// <summary>Invalid captured pixel memory still propagates its error without replacing a previous complete output.</summary>
    /// <returns>Completion after checking output, prepared-pixel ownership, and untouched collision state.</returns>
    [Fact]
    public async Task InvalidPreparedPixelsPreserveExistingOutput()
    {
        using var fixture = new OmtThumbnailFixture();
        using var cache = new TextureSourceCache();
        var root = Path.Combine(fixture.Root, "output");
        var directory = Path.Combine(root, "source");
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, "face.png");
        byte[] previous = [1, 2, 3];
        await File.WriteAllBytesAsync(destination, previous, TestContext.Current.CancellationToken);
        byte[] invalidPixels = [17];
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var request = new TextureExportRequest(fixture.Reference with { Name = "face" }, root, cache, taken,
            new CanvasImage(1, 1, 32, invalidPixels));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new TextureExportOperation().ExecuteAsync(request, TestContext.Current.CancellationToken));

        Assert.Equal(previous, await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken));
        Assert.Equal((byte)17, Assert.Single(invalidPixels));
        Assert.Empty(taken);
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories)));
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
