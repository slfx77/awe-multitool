using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Tests.Core.Formats.Mesh;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Exercises real archive reads, first-frame pixels, persistent identities and thumbnail admission boundaries.</summary>
public sealed class ArchiveImageThumbnailProducerTests
{
    /// <summary>A warm fixed-size cache entry must never stretch the Files source pixels.</summary>
    [Fact]
    public async Task GalleryKeepsNativePixelsSeparateFromFittedCacheEntries()
    {
        using var fixture = new CabinetFixture(("picture.png", CabinetThumbnailImages.Png(), false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var cache = new ApplicationThumbnailCache("AweMultitool", Path.Combine(fixture.Root, "cache"));
        var token = TestContext.Current.CancellationToken;
        var reference = source.Catalog[0].Reference;
        var fixedSize = new ArchiveImageThumbnailProducer(source, cache);
        var gallery = new ArchiveImageThumbnailProducer(source, cache) { PreserveNativePixels = true };
        Assert.Equal(208, fixedSize.Produce(reference, 208, token)!.Width);
        var native = Assert.IsType<DecodedImage>(gallery.Produce(reference, 208, token));
        Assert.Equal((2, 1), (native.Width, native.Height));
        Assert.Equal<byte>([0, 255, 0, 255, 255, 0, 0, 128], native.Pixels.ToArray());
        Assert.Equal(native.Pixels.ToArray(), gallery.Produce(reference, 208, token)!.Pixels.ToArray());
        Assert.Equal(208, fixedSize.Produce(reference, 208, token)!.Width);
    }

    /// <summary>Animated-PNG suffixes schedule the existing content decoder and show only the first frame's authored pixels.</summary>
    /// <param name="path">A lower- or upper-case animated PNG name used only as a scheduling hint.</param>
    [Theory]
    [InlineData("nested/animation.apng")]
    [InlineData("nested/animation.APNG")]
    public async Task AnimatedPngNamesRequestFirstFrameArtwork(string path)
    {
        var token = TestContext.Current.CancellationToken;
        using var animation = new Image<Rgba32>(2, 1);
        animation[0, 0] = new Rgba32(0, 255, 0, 255);
        animation[1, 0] = new Rgba32(255, 0, 0, 128);
        using var later = new Image<Rgba32>(2, 1, new Rgba32(0, 0, 255, 255));
        animation.Frames.AddFrame(later.Frames.RootFrame);
        animation.Metadata.GetPngMetadata().AnimateRootFrame = true;
        foreach (var frame in animation.Frames) frame.Metadata.GetPngMetadata().BlendMethod = PngBlendMethod.Source;
        using var encoded = new MemoryStream();
        await animation.SaveAsPngAsync(encoded, token);
        var payload = encoded.ToArray();
        using var inspection = new MemoryStream(payload, writable: false);
        var policy = new ImageFramePolicy(2, 2, 2, 32);
        var frames = ImageFrameDecoder.InspectFrames(inspection, policy, token);
        Assert.True(frames.IsComplete);
        Assert.Equal(2, frames.FrameCount);
        Assert.Equal<byte>([0, 0, 255, 255, 0, 0, 255, 255],
            ImageFrameDecoder.DecodeFrame(inspection, 1, policy, token).Pixels.ToArray());
        using var fixture = new CabinetFixture((path, payload, false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var entry = Assert.Single(source.Catalog);

        Assert.True(ArchiveImageThumbnailProducer.CanRequestThumbnail(entry));
        var image = new ArchiveImageThumbnailProducer(source, null).Produce(entry.Reference, 2,
            TestContext.Current.CancellationToken);

        Assert.NotNull(image);
        Assert.Equal((2, 1), (image.Width, image.Height));
        Assert.Equal<byte>([0, 255, 0, 255, 255, 0, 0, 128], image.Pixels.ToArray());
    }

    /// <summary>Actual bytes select the image decoder, including compressed PNG and a BMP mislabeled as PNG.</summary>
    [Fact]
    public async Task BmpPngAndDdsDecodeActualPixelsWithoutExtensionAuthority()
    {
        using var fixture = new CabinetFixture(("nested/renamed.png", CabinetThumbnailImages.Bmp(), false),
            ("nested/picture.sba", CabinetThumbnailImages.Png(), true), ("unrecognized.bin", CabinetThumbnailImages.Dds(), false),
            ("actually-audio.png", "RIFFnot-an-image"u8.ToArray(), false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var producer = new ArchiveImageThumbnailProducer(source, null);
        var token = TestContext.Current.CancellationToken;
        var bmp = producer.Produce(source.Catalog[0].Reference, 2, token);
        Assert.NotNull(bmp);
        Assert.Equal((2, 1), (bmp.Width, bmp.Height));
        Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 0, 255, 255 }, bmp.Pixels.ToArray());
        var png = producer.Produce(source.Catalog[1].Reference, 2, token);
        Assert.NotNull(png);
        Assert.Equal(new byte[] { 0, 255, 0, 255, 255, 0, 0, 128 }, png.Pixels.ToArray());
        var dds = producer.Produce(source.Catalog[2].Reference, 1, token);
        Assert.NotNull(dds);
        Assert.Equal(new byte[] { 17, 34, 51, 128 }, dds.Pixels.ToArray());
        Assert.False(ArchiveImageThumbnailProducer.CanRequestThumbnail(source.Catalog[2]));
        Assert.True(ArchiveImageThumbnailProducer.CanRequestThumbnail(source.Catalog[3]));
        Assert.Null(producer.Produce(source.Catalog[3].Reference, 2, token));
    }

    /// <summary>Distinct colors and identical bytes both retain their own duplicate record cache identities.</summary>
    [Fact]
    public async Task DuplicateNamesKeepDistinctArtworkAndPersistentEntries()
    {
        using var fixture = new CabinetFixture(("same.png", CabinetThumbnailImages.Bmp(), false),
            ("same.png", CabinetThumbnailImages.Bmp(64), false), ("same.png", CabinetThumbnailImages.Bmp(), false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var directory = Path.Combine(fixture.Root, "cache");
        var producer = new ArchiveImageThumbnailProducer(source, new ApplicationThumbnailCache("AweMultitool", directory));
        var token = TestContext.Current.CancellationToken;
        var first = producer.Produce(source.Catalog[0].Reference, 2, token);
        var second = producer.Produce(source.Catalog[1].Reference, 2, token);
        var third = producer.Produce(source.Catalog[2].Reference, 2, token);
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotNull(third);
        Assert.Equal(255, first.Pixels.Span[0]);
        Assert.Equal(64, second.Pixels.Span[0]);
        Assert.Equal(first.Pixels.ToArray(), third.Pixels.ToArray());
        Assert.Equal(3, Directory.GetFiles(directory, "*.thumb", SearchOption.AllDirectories).Length);
        Assert.All(source.Catalog, entry => Assert.Equal("same.png", entry.OriginalPath));
    }

    /// <summary>A new source and cache owner retrieve exact fitted pixels without invoking the miss decoder.</summary>
    /// <param name="cellPixels">The downscale or integer-upscale request.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(96)]
    public async Task PersistentHitAfterReopenSkipsDecoderAndPreservesFit(int cellPixels)
    {
        var payload = CabinetThumbnailImages.Png();
        using var fixture = new CabinetFixture(("image.png", payload, false));
        var directory = Path.Combine(fixture.Root, "cache");
        var token = TestContext.Current.CancellationToken;
        var expected = CanvasThumbnailer.Fit(LooseImageFile.Decode(payload, "image", TestContext.Current.CancellationToken), cellPixels, cancellationToken: TestContext.Current.CancellationToken);
        await using (var source = new InstallShieldAssetSource(fixture.Header))
        {
            var first = new ArchiveImageThumbnailProducer(source, new ApplicationThumbnailCache("AweMultitool", directory))
                .Produce(source.Catalog[0].Reference, cellPixels, token);
            Assert.NotNull(first);
            Assert.Equal(expected.Rgba, first.Pixels.ToArray());
        }
        await using var reopenedSource = new InstallShieldAssetSource(fixture.Header);
        var reopened = new ArchiveImageThumbnailProducer(reopenedSource, new ApplicationThumbnailCache("AweMultitool", directory),
            ArchiveImageThumbnailProducer.RecipeVersion, (_, _) => throw new InvalidOperationException("A persistent hit decoded."));
        var hit = reopened.Produce(reopenedSource.Catalog[0].Reference, cellPixels, token);
        Assert.NotNull(hit);
        Assert.Equal((expected.Width, expected.Height), (hit.Width, hit.Height));
        Assert.Equal(expected.Rgba, hit.Pixels.ToArray());
    }

    /// <summary>Same-size, same-timestamp content replacement with the same source ID cannot reuse stale pixels.</summary>
    [Fact]
    public async Task ActualContentHashInvalidatesSameDescriptorAndFileStamp()
    {
        using var fixture = new CabinetFixture(("image.png", CabinetThumbnailImages.Bmp(), false));
        var directory = Path.Combine(fixture.Root, "cache");
        var cache = new ApplicationThumbnailCache("AweMultitool", directory);
        var timestamp = File.GetLastWriteTimeUtc(fixture.Volume);
        string originalId;
        await using (var source = new InstallShieldAssetSource(fixture.Header))
        {
            originalId = source.Id;
            var first = new ArchiveImageThumbnailProducer(source, cache).Produce(source.Catalog[0].Reference, 2,
                TestContext.Current.CancellationToken);
            Assert.NotNull(first);
            Assert.Equal(255, first.Pixels.Span[0]);
        }
        await File.WriteAllBytesAsync(fixture.Volume, CabinetThumbnailImages.Bmp(32), TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(fixture.Volume, timestamp);
        await using var changedSource = new InstallShieldAssetSource(fixture.Header);
        Assert.Equal(originalId, changedSource.Id);
        Assert.Equal(timestamp, File.GetLastWriteTimeUtc(fixture.Volume));
        var changed = new ArchiveImageThumbnailProducer(changedSource, cache).Produce(changedSource.Catalog[0].Reference, 2,
            TestContext.Current.CancellationToken);
        Assert.NotNull(changed);
        Assert.Equal(32, changed.Pixels.Span[0]);
        Assert.Equal(2, Directory.GetFiles(directory, "*.thumb", SearchOption.AllDirectories).Length);
    }

    /// <summary>Source location, requested cell and recipe version independently change the persistent key.</summary>
    /// <param name="field">The input changed while retaining identical decoded record bytes.</param>
    [Theory]
    [InlineData("source")]
    [InlineData("cell")]
    [InlineData("recipe")]
    public async Task SourceCellAndRecipeChangesMissTheCache(string field)
    {
        var payload = CabinetThumbnailImages.Bmp();
        using var fixture = new CabinetFixture(("image.png", payload, false));
        using var otherFixture = new CabinetFixture(("image.png", payload, false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        await using var other = new InstallShieldAssetSource(otherFixture.Header);
        var cache = new ApplicationThumbnailCache("AweMultitool", Path.Combine(fixture.Root, "cache"));
        var token = TestContext.Current.CancellationToken;
        Assert.NotNull(new ArchiveImageThumbnailProducer(source, cache).Produce(source.Catalog[0].Reference, 2, token));
        var selected = field == "source" ? other : source;
        var recipe = ArchiveImageThumbnailProducer.RecipeVersion + (field == "recipe" ? "-next" : string.Empty);
        var decodes = 0;
        var changed = new ArchiveImageThumbnailProducer(selected, cache, recipe,
            (stream, name) =>
            {
                decodes++;
                var bytes = new byte[payload.Length];
                stream.ReadExactly(bytes);
                Assert.Equal(payload, bytes);
                stream.Position = 0;
                return DecodeCanvas(stream, name);
            });
        Assert.NotNull(changed.Produce(selected.Catalog[0].Reference, field == "cell" ? 4 : 2, token));
        Assert.Equal(1, decodes);
    }

    /// <summary>Cancellation before reading and after successful decode never returns or stores the obsolete pixels.</summary>
    [Fact]
    public async Task CancellationRemainsCancellationAndCannotPublish()
    {
        using var fixture = new CabinetFixture(("image.png", CabinetThumbnailImages.Bmp(), false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var directory = Path.Combine(fixture.Root, "cache");
        var cache = new ApplicationThumbnailCache("AweMultitool", directory);
        var reference = source.Catalog[0].Reference;
        var producer = new ArchiveImageThumbnailProducer(source, cache);
        Assert.Throws<OperationCanceledException>(() => producer.Produce(reference, 2, new CancellationToken(true)));
        Assert.False(Directory.Exists(directory));
        using var cancellation = new CancellationTokenSource();
        string? preparedPath = null;
        var interrupted = new ArchiveImageThumbnailProducer(source, cache, ArchiveImageThumbnailProducer.RecipeVersion,
            (stream, name) =>
            {
                preparedPath = Assert.IsType<FileStream>(stream).Name;
                var image = DecodeCanvas(stream, name);
                cancellation.Cancel();
                return image;
            });
        Assert.Throws<OperationCanceledException>(() => interrupted.Produce(reference, 2, cancellation.Token));
        AssertPreparedFileRetired(preparedPath);
        Assert.Empty(Directory.GetFiles(directory, "*.thumb", SearchOption.AllDirectories));
        Assert.NotNull(producer.Produce(reference, 2, TestContext.Current.CancellationToken));
    }

    /// <summary>Stale volume stamps and foreign, invented or occurrence-qualified references fail before a cache hit.</summary>
    [Fact]
    public async Task ChangedSourceAndInvalidReferencesCannotReuseValidArtwork()
    {
        using var fixture = new CabinetFixture(("image.png", CabinetThumbnailImages.Bmp(), false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var producer = new ArchiveImageThumbnailProducer(source,
            new ApplicationThumbnailCache("AweMultitool", Path.Combine(fixture.Root, "cache")));
        var reference = source.Catalog[0].Reference;
        var token = TestContext.Current.CancellationToken;
        Assert.NotNull(producer.Produce(reference, 2, token));
        Assert.Throws<ArgumentException>(() => producer.Produce(new AssetReference("foreign", reference.Path), 2, token));
        Assert.Throws<ArgumentException>(() => producer.Produce(new AssetReference(source.Id, "image.png"), 2, token));
        Assert.Throws<NotSupportedException>(() => producer.Produce(new AssetReference(source.Id, reference.Path, "other"), 2, token));
        await source.DisposeAsync();
        await using var current = new InstallShieldAssetSource(fixture.Header);
        var currentProducer = new ArchiveImageThumbnailProducer(current,
            new ApplicationThumbnailCache("AweMultitool", Path.Combine(fixture.Root, "cache")));
        File.SetLastWriteTimeUtc(fixture.Volume, File.GetLastWriteTimeUtc(fixture.Volume).AddSeconds(5));
        Assert.Throws<IOException>(() => currentProducer.Produce(reference, 2, token));
        Assert.Throws<ObjectDisposedException>(() => producer.Produce(reference, 2, token));
    }

    /// <summary>A warmed persistent entry cannot substitute for bytes from a now-missing payload volume.</summary>
    [Fact]
    public async Task MissingVolumeCannotReturnWarmedArtwork()
    {
        using var fixture = new CabinetFixture(("image.png", CabinetThumbnailImages.Bmp(), false));
        var directory = Path.Combine(fixture.Root, "cache");
        var token = TestContext.Current.CancellationToken;
        await using (var source = new InstallShieldAssetSource(fixture.Header))
        {
            Assert.NotNull(new ArchiveImageThumbnailProducer(source, new ApplicationThumbnailCache("AweMultitool", directory))
                .Produce(source.Catalog[0].Reference, 2, token));
        }
        File.Delete(fixture.Volume);
        await using var reopened = new InstallShieldAssetSource(fixture.Header);
        var producer = new ArchiveImageThumbnailProducer(reopened, new ApplicationThumbnailCache("AweMultitool", directory),
            ArchiveImageThumbnailProducer.RecipeVersion, (_, _) => throw new InvalidOperationException("Missing source decoded."));
        Assert.Throws<FileNotFoundException>(() => producer.Produce(reopened.Catalog[0].Reference, 2, token));
        Assert.Single(Directory.GetFiles(directory, "*.thumb", SearchOption.AllDirectories));
    }

    /// <summary>Unknown content and truncated supported formats return no artwork and do not persist negative results.</summary>
    [Fact]
    public async Task MalformedImagesReturnNullWithoutPoisoningPersistence()
    {
        using var fixture = new CabinetFixture(("unknown.png", "not an image"u8.ToArray(), false),
            ("broken.dds", "DDS "u8.ToArray(), false), ("broken.bmp", CabinetThumbnailImages.Bmp()[..54], false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var directory = Path.Combine(fixture.Root, "cache");
        var producer = new ArchiveImageThumbnailProducer(source, new ApplicationThumbnailCache("AweMultitool", directory));
        foreach (var entry in source.Catalog)
            Assert.Null(producer.Produce(entry.Reference, 2, TestContext.Current.CancellationToken));
        Assert.True(!Directory.Exists(directory) || Directory.GetFiles(directory, "*.thumb", SearchOption.AllDirectories).Length == 0);
    }

    /// <summary>Declared byte limits are checked before any missing volume can be opened, including compressed storage size.</summary>
    /// <param name="field">The native stored or expanded length to place above the thumbnail limit.</param>
    [Theory]
    [InlineData("expanded")]
    [InlineData("stored")]
    public async Task OversizedRecordIsRejectedBeforeOpeningPayload(string field)
    {
        using var fixture = new CabinetFixture(("image.png", CabinetThumbnailImages.Bmp(), true));
        var token = TestContext.Current.CancellationToken;
        var header = await File.ReadAllBytesAsync(fixture.Header, token);
        var position = 0x80 + 4 + (field == "expanded" ? 0x0A : 0x0E);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(position), ArchiveImageThumbnailProducer.MaximumPayloadBytes + 1u);
        await File.WriteAllBytesAsync(fixture.Header, header, token);
        await using var source = new InstallShieldAssetSource(fixture.Header);
        File.Delete(fixture.Volume);
        var directory = Path.Combine(fixture.Root, "cache");
        var producer = new ArchiveImageThumbnailProducer(source, new ApplicationThumbnailCache("AweMultitool", directory));
        Assert.False(ArchiveImageThumbnailProducer.CanRequestThumbnail(source.Catalog[0]));
        Assert.Null(producer.Produce(source.Catalog[0].Reference, 2, token));
        Assert.False(Directory.Exists(directory));
    }

    /// <summary>The inclusive byte boundary reaches source admission while the next byte cannot open a volume.</summary>
    [Fact]
    public async Task ExactRecordByteBoundaryIsAdmitted()
    {
        using var fixture = new Is7CabinetExportFixture(("image.png", CabinetThumbnailImages.Bmp(),
            (ulong)ArchiveImageThumbnailProducer.MaximumPayloadBytes));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        File.Delete(fixture.Volume);
        Assert.True(ArchiveImageThumbnailProducer.CanRequestThumbnail(source.Catalog[0]));
        var producer = new ArchiveImageThumbnailProducer(source, null);
        Assert.Throws<FileNotFoundException>(() => producer.Produce(source.Catalog[0].Reference, 2,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Identified pixel count and edge limits reject before the decoder seam, with inclusive boundaries retained.</summary>
    /// <param name="width">The independently authored BMP header width.</param>
    /// <param name="height">The independently authored BMP header height.</param>
    /// <param name="admitted">Whether identification should reach the test decoder.</param>
    [Theory]
    [InlineData(8192, 1, true)]
    [InlineData(8193, 1, false)]
    [InlineData(4096, 4096, true)]
    [InlineData(4096, 4097, false)]
    public async Task ImageDimensionsAreBoundedBeforeFullDecode(int width, int height, bool admitted)
    {
        using var fixture = new CabinetFixture(("image.png", CabinetThumbnailImages.DeclaredBmp(width, height), false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var decodes = 0;
        var producer = new ArchiveImageThumbnailProducer(source, null, ArchiveImageThumbnailProducer.RecipeVersion,
            (_, _) => { decodes++; return new CanvasImage(1, 1, 32, [255, 0, 0, 255]); });
        var result = producer.Produce(source.Catalog[0].Reference, 1, TestContext.Current.CancellationToken);
        Assert.Equal(admitted ? 1 : 0, decodes);
        Assert.Equal(admitted, result is not null);
    }

    /// <summary>Oversized cells cannot bypass limits through an uncached path or open any source volume.</summary>
    [Fact]
    public async Task CellLimitAppliesWithAndWithoutCache()
    {
        using var fixture = new CabinetFixture(("image.png", CabinetThumbnailImages.Bmp(), false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        File.Delete(fixture.Volume);
        var producer = new ArchiveImageThumbnailProducer(source, null);
        var reference = source.Catalog[0].Reference;
        var token = TestContext.Current.CancellationToken;
        Assert.Null(producer.Produce(reference, ArchiveImageThumbnailProducer.MaximumCellPixels + 1, token));
        Assert.Throws<FileNotFoundException>(() => producer.Produce(reference, ArchiveImageThumbnailProducer.MaximumCellPixels, token));
        Assert.Throws<ArgumentOutOfRangeException>(() => producer.Produce(reference, 0, token));
    }

    /// <summary>An animated image contributes its first frame only; later frame colors never replace it.</summary>
    [Fact]
    public async Task AnimatedGifUsesOnlyItsFirstFrame()
    {
        var payload = CabinetThumbnailImages.Gif();
        using (var decoded = Image.Load<Rgba32>(payload))
        {
            Assert.Equal(2, decoded.Frames.Count);
            Assert.Equal(new Rgba32(0, 0, 255, 255), decoded.Frames[1][0, 0]);
        }
        using var fixture = new CabinetFixture(("animated.gif", payload, false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var actual = new ArchiveImageThumbnailProducer(source, null).Produce(source.Catalog[0].Reference, 1,
            TestContext.Current.CancellationToken);
        Assert.NotNull(actual);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, actual.Pixels.ToArray());
    }

    /// <summary>A zero-width later-frame header is not decoded by the first-frame recipe.</summary>
    [Fact]
    public async Task LaterGifFrameIsNeverDecoded()
    {
        var payload = CabinetThumbnailImages.Gif();
        payload[39] = 0; // The second frame declares zero width; the logical screen and first frame remain one pixel.
        var fullDecodeError = Record.Exception(() => { using var image = Image.Load<Rgba32>(payload); });
        Assert.NotNull(fullDecodeError);
        Assert.IsType<InvalidImageContentException>(fullDecodeError);
        using var fixture = new CabinetFixture(("animated.gif", payload, false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var actual = new ArchiveImageThumbnailProducer(source, null).Produce(source.Catalog[0].Reference, 1,
            TestContext.Current.CancellationToken);
        Assert.NotNull(actual);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, actual.Pixels.ToArray());
    }

    /// <summary>Optional cache failure keeps independent pixels and the borrowed archive usable without source-directory writes.</summary>
    [Fact]
    public async Task UnavailableCacheKeepsOwnedPixelsAndBorrowedSourceUsable()
    {
        using var fixture = new CabinetFixture(("image.png", CabinetThumbnailImages.Bmp(), false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var blocked = Path.Combine(fixture.Root, "blocked");
        await File.WriteAllTextAsync(blocked, "occupied", new UTF8Encoding(false, true), TestContext.Current.CancellationToken);
        var cache = new ApplicationThumbnailCache("AweMultitool", Path.Combine(blocked, "cache"));
        var actual = new ArchiveImageThumbnailProducer(source, cache).Produce(source.Catalog[0].Reference, 2,
            TestContext.Current.CancellationToken);
        Assert.NotNull(actual);
        Assert.Equal(255, actual.Pixels.Span[0]);
        Assert.NotNull(cache.LastError);
        using var stream = await source.OpenReadAsync(source.Catalog[0].Reference, TestContext.Current.CancellationToken);
        Assert.Equal(CabinetThumbnailImages.Bmp().Length, stream.Length);
        await source.DisposeAsync();
        Assert.Equal(255, actual.Pixels.Span[0]);
        Assert.Equal(3, Directory.GetFiles(fixture.Root).Length);
        Assert.Empty(Directory.GetDirectories(fixture.Root));
    }

    /// <summary>The existing persisted key schema remains readable without invoking a new miss decoder.</summary>
    [Fact]
    public async Task ExistingArrayHashCacheIdentityRemainsReadable()
    {
        var payload = CabinetThumbnailImages.Png();
        using var fixture = new CabinetFixture(("image.png", payload, true));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var entry = Assert.Single(source.Catalog);
        var token = TestContext.Current.CancellationToken;
        var cache = new ApplicationThumbnailCache("AweMultitool", Path.Combine(fixture.Root, "cache"));
        using var identity = new MemoryStream();
        using (var writer = new BinaryWriter(identity, new UTF8Encoding(false, true), leaveOpen: true))
        {
            // Persist the pre-streaming v1 schema with its original array SHA-256, independently of the producer.
            foreach (var field in new[] { "awt-cabinet-thumbnail-key-v1", ArchiveImageThumbnailProducer.RecipeVersion,
                         source.SourcePath, source.CatalogFingerprint, entry.Reference.SourceId, entry.Reference.Path,
                         entry.OriginalPath, "companions:none" }) writer.Write(field);
            writer.Write(entry.Index);
            writer.Write(entry.Volume);
            writer.Write(entry.Offset);
            writer.Write(entry.Length);
            writer.Write(entry.StoredLength);
            writer.Write(entry.IsCompressed);
            writer.Write(1);
            writer.Write(SHA256.HashData(payload));
        }
        var key = new ThumbnailCacheKey(identity.ToArray());
        byte[] expectedPixels = [13, 27, 41, 255];
        var expected = new DecodedImage(1, 1, expectedPixels);
        Assert.True(cache.TryOpen(token)!.TryStore(key, expected, token));
        var producer = new ArchiveImageThumbnailProducer(source, cache, ArchiveImageThumbnailProducer.RecipeVersion,
            (_, _) => throw new InvalidOperationException("The original persisted identity missed."));

        var result = producer.Produce(entry.Reference, 1, token);

        Assert.NotNull(result);
        Assert.Equal(expected.Pixels.ToArray(), result.Pixels.ToArray());
    }

    /// <summary>A sequential record is captured through bounded reads, decoded from one file and rehashed for cache hits.</summary>
    [Fact]
    public async Task SequentialRecordUsesBoundedSnapshotForMissAndHit()
    {
        const int length = 8 * 1024 * 1024;
        var prefix = CabinetThumbnailImages.Bmp();
        // The virtual stream's trailing bytes belong to the declared BMP file, not an inconsistent tail.
        BinaryPrimitives.WriteUInt32LittleEndian(prefix.AsSpan(2), length);
        using var fixture = new Is7CabinetExportFixture(("image.png", prefix, (ulong)length));
        await using var archive = new InstallShieldAssetSource(fixture.Header);
        await using var source = new StreamingThumbnailSource(archive, prefix, length);
        var reference = Assert.Single(source.Catalog).Reference;
        var cache = new ApplicationThumbnailCache("AweMultitool", Path.Combine(fixture.Root, "cache"));
        var decodes = 0;
        string? preparedPath = null;
        var producer = new ArchiveImageThumbnailProducer(source, cache, ArchiveImageThumbnailProducer.RecipeVersion,
            (stream, name) =>
            {
                decodes++;
                var input = Assert.IsType<FileStream>(stream);
                preparedPath = input.Name;
                Assert.False(input.CanWrite);
                Assert.Equal(0, input.Position);
                Assert.Equal(length, input.Length);
                Assert.Equal("image.png", name);
                Assert.True(Assert.Single(source.Opened).Disposed);
                input.Position = length - 1;
                Assert.Equal(0xA5, input.ReadByte());
                input.Position = 0;
                return DecodeCanvas(input, name);
            });
        var token = TestContext.Current.CancellationToken;

        var first = producer.Produce(reference, 2, token);
        Assert.NotNull(first);
        Assert.Equal(1, decodes);
        Assert.Single(source.Opened);
        Assert.Single(Directory.GetFiles(Path.Combine(fixture.Root, "cache"), "*.thumb", SearchOption.AllDirectories));
        AssertPreparedFileRetired(preparedPath);
        var hit = producer.Produce(reference, 2, token);

        Assert.NotNull(hit);
        Assert.Equal<byte>([255, 0, 0, 255, 0, 0, 255, 255], first.Pixels.ToArray());
        Assert.Equal(first.Pixels.ToArray(), hit.Pixels.ToArray());
        Assert.Equal(1, decodes);
        Assert.Equal(2, source.Opened.Count);
        Assert.All(source.Opened, stream =>
        {
            Assert.True(stream.Disposed);
            Assert.Equal(length, stream.BytesRead);
            Assert.InRange(stream.MaximumReadRequest, 1, 64 * 1024);
        });
        Assert.False(source.Disposed);
    }

    /// <summary>Both declined image data and unexpected decoder defects retire their exact prepared file and directory.</summary>
    /// <param name="malformed">Whether the decoder reports a normal unreadable image instead of an unexpected failure.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreparedFileRetiresWhenDecoderFails(bool malformed)
    {
        using var fixture = new CabinetFixture(("image.png", CabinetThumbnailImages.Bmp(), false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        string? preparedPath = null;
        var producer = new ArchiveImageThumbnailProducer(source, null, ArchiveImageThumbnailProducer.RecipeVersion,
            (stream, _) =>
            {
                preparedPath = Assert.IsType<FileStream>(stream).Name;
                if (malformed) throw new InvalidDataException("declined fixture");
                throw new InvalidOperationException("decoder fixture failure");
            });
        var reference = Assert.Single(source.Catalog).Reference;
        var token = TestContext.Current.CancellationToken;

        if (malformed) Assert.Null(producer.Produce(reference, 2, token));
        else Assert.Equal("decoder fixture failure", Assert.Throws<InvalidOperationException>(() =>
            producer.Produce(reference, 2, token)).Message);

        AssertPreparedFileRetired(preparedPath);
        Assert.NotNull(new ArchiveImageThumbnailProducer(source, null).Produce(reference, 2, token));
    }

    /// <summary>Cancellation during sequential capture closes the admitted source before any decode or cache publication.</summary>
    [Fact]
    public async Task SequentialCaptureCancellationRetiresInputWithoutDecoding()
    {
        const int length = 192 * 1024;
        var prefix = CabinetThumbnailImages.Bmp();
        using var fixture = new Is7CabinetExportFixture(("image.png", prefix, (ulong)length));
        await using var archive = new InstallShieldAssetSource(fixture.Header);
        using var cancellation = new CancellationTokenSource();
        await using var source = new StreamingThumbnailSource(archive, prefix, length)
        {
            OnRead = _ => cancellation.Cancel()
        };
        var directory = Path.Combine(fixture.Root, "cache");
        var producer = new ArchiveImageThumbnailProducer(source, new ApplicationThumbnailCache("AweMultitool", directory),
            ArchiveImageThumbnailProducer.RecipeVersion, (_, _) => throw new InvalidOperationException("Canceled capture decoded."));

        var failure = Assert.ThrowsAny<OperationCanceledException>(() =>
            producer.Produce(Assert.Single(source.Catalog).Reference, 2, cancellation.Token));
        Assert.Equal(cancellation.Token, failure.CancellationToken);

        var stream = Assert.Single(source.Opened);
        Assert.True(stream.Disposed);
        Assert.InRange(stream.BytesRead, 1, 64 * 1024);
        Assert.InRange(stream.MaximumReadRequest, 1, 64 * 1024);
        Assert.False(source.Disposed);
        Assert.False(Directory.Exists(directory));
    }

    /// <summary>Uses the same stream-capable decoder in observed miss callbacks without constructing encoded input arrays.</summary>
    private static CanvasImage DecodeCanvas(Stream stream, string name)
    {
        var decoded = TextureThumbnailDecoder.Decode(stream, name, TestContext.Current.CancellationToken);
        return new CanvasImage(decoded.Width, decoded.Height, 32, decoded.Pixels.ToArray());
    }

    /// <summary>Checks only the observed request's own prepared paths, without inspecting other concurrent temporary files.</summary>
    private static void AssertPreparedFileRetired(string? path)
    {
        Assert.NotNull(path);
        Assert.False(File.Exists(path));
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    }

    /// <summary>Borrows real archive metadata while exposing the existing virtual sequential stream fixture.</summary>
    private sealed class StreamingThumbnailSource(IArchiveAssetSource source, byte[] prefix, long length) : IArchiveAssetSource
    {
        /// <inheritdoc />
        public string Id => source.Id;
        /// <inheritdoc />
        public string DisplayName => source.DisplayName;
        /// <inheritdoc />
        public StringComparer PathComparer => source.PathComparer;
        /// <inheritdoc />
        public string SourcePath => source.SourcePath;
        /// <inheritdoc />
        public string CatalogFingerprint => source.CatalogFingerprint;
        /// <inheritdoc />
        public int FormatVersion => source.FormatVersion;
        /// <inheritdoc />
        public ArchiveSourceKind Kind => source.Kind;
        /// <inheritdoc />
        public IReadOnlyList<ArchiveCatalogEntry> Catalog => source.Catalog;
        /// <summary>Whether this borrowed adapter was explicitly retired.</summary>
        internal bool Disposed { get; private set; }
        /// <summary>The exact input lifetimes and bounded read requests.</summary>
        internal List<AseTextureStreamingStream> Opened { get; } = [];
        /// <summary>An optional cancellation trigger after bytes are read.</summary>
        internal Action<long>? OnRead { get; init; }
        /// <inheritdoc />
        public ArchiveCatalogEntry GetEntry(AssetReference reference)
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            return source.GetEntry(reference);
        }
        /// <inheritdoc />
        public IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null, CancellationToken cancellationToken = default) =>
            source.EnumerateAsync(prefix, cancellationToken);
        /// <inheritdoc />
        public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _ = GetEntry(reference);
            var stream = new AseTextureStreamingStream(prefix, length, seekable: false, count => OnRead?.Invoke(count));
            Opened.Add(stream);
            return ValueTask.FromResult<Stream>(stream);
        }
        /// <inheritdoc />
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }
}
