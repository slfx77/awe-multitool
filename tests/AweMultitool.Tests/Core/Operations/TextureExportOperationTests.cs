using System.Buffers.Binary;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;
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

    /// <summary>Explicit later-frame and authored-mip exports use captured pixels beside unchanged legacy base-image output.</summary>
    /// <param name="authoredMip">Whether the source is a two-level DDS rather than a two-frame GIF.</param>
    /// <returns>Completion after exact stored pixels, dimensions, names and source ownership are verified.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisplayedSubresourcePreservesAuthoredPixelsAndLegacyBaseName(bool authoredMip)
    {
        var payload = authoredMip ? AuthoredMipChain() : CabinetThumbnailImages.Gif();
        using var fixture = new LooseImageThumbnailFixture(payload);
        using var cache = new TextureSourceCache();
        var reference = fixture.Reference with { Name = "portrait", RelativeDirectory = "ui" };
        var identity = reference.Key;
        var frame = authoredMip ? 0 : 1;
        var mip = authoredMip ? 1 : 0;
        var preview = TexturePreviewPreparation.Read(LooseTextureSource.Instance, reference, mip, frame,
            TestContext.Current.CancellationToken);
        var expected = new CanvasImage(1, 1, 32, authoredMip ? [17, 34, 51, 128] : [0, 0, 255, 255]);
        Assert.Equal(expected.Rgba, preview.Image.Rgba);
        Assert.Equal((frame, mip), (preview.FrameIndex, preview.Level));
        var root = Path.Combine(fixture.Root, "output");
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var operation = new TextureExportOperation();
        var legacy = new TextureExportRequest(reference, root, cache, taken);
        Assert.True(await operation.ExecuteAsync(legacy, TestContext.Current.CancellationToken));
        byte[] redPixel = [255, 0, 0, 255];
        var baseImage = new CanvasImage(authoredMip ? 2 : 1, authoredMip ? 2 : 1, 32,
            Enumerable.Repeat(redPixel, authoredMip ? 4 : 1).SelectMany(pixel => pixel).ToArray());
        var basePath = Path.Combine(root, "loose", "ui", "portrait.png");
        AssertPixels(basePath, baseImage);
        var reserved = Assert.Single(taken);
        var captured = legacy with { PreparedImage = preview.Image, Subresource = (frame, mip) };

        using (var exclusive = File.Open(reference.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True(await operation.ExecuteAsync(captured, TestContext.Current.CancellationToken));
            Assert.Equal(payload.LongLength, exclusive.Length);
        }

        AssertPixels(Path.Combine(root, "loose", "ui", $"portrait.frame-{frame}.mip-{mip}.png"), expected);
        AssertPixels(basePath, baseImage);
        Assert.Equal(2, Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length);
        Assert.Same(reference, captured.Reference);
        Assert.Same(preview.Image, captured.PreparedImage);
        Assert.Equal(identity, captured.Reference.Key);
        Assert.Equal("portrait", captured.Reference.Name);
        Assert.Equal(reserved, Assert.Single(taken));
    }

    /// <summary>Subresource labels cannot silently decode base pixels or publish negative frame or mip identities.</summary>
    /// <param name="frame">The captured frame index to validate.</param>
    /// <param name="mip">The captured mip index to validate.</param>
    /// <param name="hasPixels">Whether independently prepared pixels accompany the requested identity.</param>
    /// <returns>Completion after refusal without output, source reads or collision reservation.</returns>
    [Theory]
    [InlineData(-1, 0, true)]
    [InlineData(0, -1, true)]
    [InlineData(1, 0, false)]
    public async Task InvalidSubresourceCaptureCannotFallBackToBaseDecode(int frame, int mip, bool hasPixels)
    {
        using var fixture = new OmtThumbnailFixture();
        using var cache = new TextureSourceCache();
        var image = hasPixels ? fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken) : null;
        var root = Path.Combine(fixture.Root, "output");
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var request = new TextureExportRequest(fixture.Reference, root, cache, taken, image, Subresource: (frame, mip));

        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            new TextureExportOperation().ExecuteAsync(request, TestContext.Current.CancellationToken));

        Assert.False(Directory.Exists(root));
        Assert.False(File.Exists(fixture.Reference.SourcePath));
        Assert.Empty(taken);
    }

    /// <summary>Canceling an explicit capture retains its existing suffixed output and never changes base output or batch reservations.</summary>
    /// <returns>Completion after the original cancellation token and all previously published bytes are verified.</returns>
    [Fact]
    public async Task CanceledDisplayedSubresourcePreservesPublishedOutput()
    {
        using var fixture = new OmtThumbnailFixture();
        using var cache = new TextureSourceCache();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var root = Path.Combine(fixture.Root, "output");
        var directory = Path.Combine(root, "source");
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, "face.frame-0.mip-0.png");
        byte[] previous = [7, 8, 9];
        await File.WriteAllBytesAsync(destination, previous, TestContext.Current.CancellationToken);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var request = new TextureExportRequest(fixture.Reference with { Name = "face" }, root, cache, taken,
            fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken), Subresource: (0, 0));
        await cancellation.CancelAsync();

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new TextureExportOperation().ExecuteAsync(request, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(previous, await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken));
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories)));
        Assert.Empty(taken);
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

    /// <summary>An authored double-extension source cannot overwrite an earlier fallback, even when that earlier decode fails.</summary>
    /// <param name="malformedFallback">Whether the second source reserves its fallback but cannot decode.</param>
    /// <returns>Completion after every successful source's exact pixels and independent output folder are verified.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AuthoredLooseFallbackPreservesPixelsAndFailedReservations(bool malformedFallback)
    {
        using var fixture = new OmtThumbnailFixture();
        using var cache = new TextureSourceCache();
        var token = TestContext.Current.CancellationToken;
        var red = new CanvasImage(1, 1, 32, [255, 0, 0, 255]);
        var blue = new CanvasImage(1, 1, 32, [0, 0, 255, 128]);
        var green = new CanvasImage(1, 1, 32, [0, 255, 0, 64]);
        var first = Path.Combine(fixture.Root, "face.png");
        var fallback = Path.Combine(fixture.Root, "face.tga");
        var authored = Path.Combine(fixture.Root, "face.tga.png");
        await WritePngAsync(first, red, token);
        if (malformedFallback)
        {
            byte[] malformed = [1, 2, 3];
            await File.WriteAllBytesAsync(fallback, malformed, token);
        }
        else await WritePngAsync(fallback, blue, token);
        await WritePngAsync(authored, green, token);
        var root = Path.Combine(fixture.Root, "output");
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var requests = new SequentialOperationRequest<TextureExportRequest, bool>(
        [
            new(Loose(first, "portraits"), root, cache, taken),
            new(Loose(fallback, "portraits"), root, cache, taken),
            new(Loose(authored, "portraits"), root, cache, taken),
            new(Loose(authored, "other"), root, cache, taken)
        ]);
        await using var job = new OwnedSequentialJob<TextureExportRequest, bool>(new TextureExportOperation());

        var result = await job.RunAsync(requests, cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Equal(4, result.Results.Count);
        Assert.True(result.Results[0].Result);
        Assert.Equal(!malformedFallback, result.Results[1].Result);
        Assert.True(result.Results[2].Result);
        Assert.True(result.Results[3].Result);
        var portraits = Path.Combine(root, "loose", "portraits");
        AssertPixels(Path.Combine(portraits, "face.png"), red);
        if (malformedFallback) Assert.False(File.Exists(Path.Combine(portraits, "face.tga.png")));
        else AssertPixels(Path.Combine(portraits, "face.tga.png"), blue);
        AssertPixels(Path.Combine(portraits, "face.tga.png.png"), green);
        AssertPixels(Path.Combine(root, "loose", "other", "face.tga.png"), green);
        Assert.Equal(malformedFallback ? 3 : 4, Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Further fallback collisions skip already published authored suffixes with the batch's case-insensitive comparison.</summary>
    /// <returns>Completion after four independently colored original images survive the ordered export.</returns>
    [Fact]
    public async Task LooseFallbackSkipsAuthoredOrdinalWithoutReplacingPixels()
    {
        using var fixture = new OmtThumbnailFixture();
        using var cache = new TextureSourceCache();
        var token = TestContext.Current.CancellationToken;
        string[] names = ["face.tga-2.png", "face.tga.png", "face.png", "Face.TGA"];
        CanvasImage[] images =
        [
            new(1, 1, 32, [17, 34, 51, 255]), new(1, 1, 32, [68, 85, 102, 128]),
            new(1, 1, 32, [119, 136, 153, 64]), new(1, 1, 32, [170, 187, 204, 0])
        ];
        var root = Path.Combine(fixture.Root, "output");
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var requests = new List<TextureExportRequest>();
        for (var index = 0; index < names.Length; index++)
        {
            var source = Path.Combine(fixture.Root, names[index]);
            await WritePngAsync(source, images[index], token);
            requests.Add(new TextureExportRequest(Loose(source), root, cache, taken));
        }
        await using var job = new OwnedSequentialJob<TextureExportRequest, bool>(new TextureExportOperation());

        var result = await job.RunAsync(new SequentialOperationRequest<TextureExportRequest, bool>(requests),
            cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Equal(4, result.Results.Count);
        Assert.All(result.Results, item => Assert.True(item.Result));
        var directory = Path.Combine(root, "loose");
        AssertPixels(Path.Combine(directory, "face.tga-2.png"), images[0]);
        AssertPixels(Path.Combine(directory, "face.tga.png"), images[1]);
        AssertPixels(Path.Combine(directory, "face.png"), images[2]);
        AssertPixels(Path.Combine(directory, "Face.TGA-3.png"), images[3]);
        Assert.Equal(4, Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length);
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

    /// <summary>Shared CLI recovery preserves a positioned borrowed payload through cancellation, malformed data and a later exact publication.</summary>
    /// <returns>Completion after checking the original token, source bytes/cursor, failure category and published pixels.</returns>
    [Fact]
    public async Task PayloadRecoveryPreservesBorrowedOriginAndCancellation()
    {
        using var fixture = new OmtThumbnailFixture();
        byte[] original = [7, 8, 9, .. fixture.Payload];
        var encoded = original.ToArray();
        using var payload = new MemoryStream(encoded, writable: false);
        payload.Position = 3;
        var output = Path.Combine(fixture.Root, "output");
        var operation = TextureExportOperation.CreatePayloadRecovery();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();

        var canceled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            operation.ExecuteAsync((payload, "face", output), cancellation.Token));

        Assert.Equal(cancellation.Token, canceled.CancellationToken);
        Assert.Equal(3, payload.Position);
        Assert.True(payload.CanRead);
        Assert.False(Directory.Exists(output));
        encoded[3] = (byte)'!';

        var failed = await operation.ExecuteAsync((payload, "face", output), TestContext.Current.CancellationToken);

        Assert.False(failed.IsSuccess);
        Assert.IsType<InvalidDataException>(failed.Failure);
        Assert.Equal(3, payload.Position);
        Assert.True(payload.CanRead);
        Assert.False(Directory.Exists(output));
        encoded[3] = original[3];

        var written = await operation.ExecuteAsync((payload, "face", output), TestContext.Current.CancellationToken);

        Assert.True(written.IsSuccess);
        Assert.Null(written.Failure);
        Assert.Equal((3, 2, 32), written.Value);
        Assert.Equal(3, payload.Position);
        Assert.Equal(original, payload.ToArray());
        AssertPixels(Path.Combine(output, "face.png"), fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
    }

    /// <summary>Constructs one original loose occurrence without querying the browser or changing its display stem.</summary>
    /// <param name="path">The independently owned fixture source path.</param>
    /// <param name="relativeDirectory">The original folder below the input root.</param>
    /// <returns>A captured reference for the real loose image decoder.</returns>
    private static CanvasRef Loose(string path, string relativeDirectory = "") => new()
    {
        Origin = CanvasOrigin.LooseFile,
        SourcePath = path,
        Name = Path.GetFileNameWithoutExtension(path),
        RelativeDirectory = relativeDirectory
    };

    /// <summary>Authors exact RGBA source pixels; the production decoder sniffs PNG independently of the fixture's filename.</summary>
    /// <param name="path">The fixture-owned original source path.</param>
    /// <param name="image">Independent expected pixels, including hidden RGB and partial alpha.</param>
    /// <param name="token">The current test lifetime.</param>
    /// <returns>Completion after the original encoded source is closed.</returns>
    private static async Task WritePngAsync(string path, CanvasImage image, CancellationToken token)
    {
        using var encoded = Image.LoadPixelData<Rgba32>(image.Rgba, image.Width, image.Height);
        await encoded.SaveAsPngAsync(path, token);
    }

    /// <summary>Authors a red two-by-two DDS base and an independently colored one-pixel mip with partial alpha.</summary>
    /// <returns>Two physically stored uncompressed levels; the lower pixels cannot come from scaling the base.</returns>
    private static byte[] AuthoredMipChain()
    {
        var bytes = new byte[148];
        CabinetThumbnailImages.Dds().AsSpan(0, 128).CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 0x2100F);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), 2);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 2);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20), 8);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), 2);
        for (var pixel = 0; pixel < 4; pixel++)
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(128 + pixel * 4), 0xFFFF0000);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(144), 0x80112233);
        return bytes;
    }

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
