using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Formats.Audio;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks same-open preview admission before temporary copying, including forward-only archive inputs.</summary>
public sealed class ArchivePreviewMaterializationTests
{
    /// <summary>Recognized over-budget inputs fail their format policy before trying to copy the declared missing body.</summary>
    /// <param name="format">Actual leading bytes, deliberately unrelated to the original or exported suffix.</param>
    [Theory]
    [InlineData("bmp")]
    [InlineData("dds")]
    [InlineData("canvas")]
    [InlineData("png")]
    [InlineData("glb")]
    public async Task OversizedRecognizedPrefixRefusesBeforeBodyCopy(string format)
    {
        var prefix = format switch
        {
            "bmp" => CabinetThumbnailImages.Bmp(),
            "dds" => CabinetThumbnailImages.Dds(),
            "canvas" => "OmCv"u8.ToArray(),
            // Dimension metadata is absent: encoded-image admission must not depend on identifying it.
            "png" => new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 },
            _ => "glTF"u8.ToArray()
        };
        await using var source = new ArchiveModelTestSource { ForwardOnly = true };
        var entry = source.Add("payloads", "misleading.wav", prefix, declaredLength: 1024 * 1024);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var token = TestContext.Current.CancellationToken;
        if (format == "glb")
        {
            var failure = await Assert.ThrowsAsync<InvalidDataException>(() =>
                ArchiveEntryMaterialization.CreatePreviewAsync(catalog, entry.Reference, 4, 512, 512, token));
            Assert.Equal("GLB preview exceeds its encoded byte limit.", failure.Message);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<LocalizedPreviewException>(() =>
                ArchiveEntryMaterialization.CreatePreviewAsync(catalog, entry.Reference, 4, 512, 512, token));
            Assert.Equal("Archive.ImageByteLimit", failure.ResourceKey);
        }
        Assert.Equal(entry.Reference, Assert.Single(source.Opened));
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Header dimensions can reject an admitted encoded image before any pixel decoding or body copying.</summary>
    [Fact]
    public async Task AvailableDimensionsRetainTheIndependentPixelLimit()
    {
        await using var source = new ArchiveModelTestSource { ForwardOnly = true };
        var entry = source.Add("", "small.dat", CabinetThumbnailImages.DeclaredBmp(1000, 1000), 4096);
        var failure = await Assert.ThrowsAsync<LocalizedPreviewException>(() =>
            ArchiveEntryMaterialization.CreatePreviewAsync(AssetBrowserCatalog.FromArchive(source), entry.Reference,
                4, 4096, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("Archive.PixelLimit", failure.ResourceKey);
        Assert.Single(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
    }

    /// <summary>Inclusive encoded limits preserve exact pixels and original source ownership for both stream capabilities.</summary>
    /// <param name="forwardOnly">Whether the archive cursor forbids seeking, as compressed cabinet records do.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdmittedImageCopiesOnceAndRetainsExistingDecode(bool forwardOnly)
    {
        var bytes = CabinetThumbnailImages.Bmp();
        await using var source = new ArchiveModelTestSource { ForwardOnly = forwardOnly };
        var entry = source.Add("", "actually-a-wave.wav", bytes);
        var token = TestContext.Current.CancellationToken;
        string path;
        await using (var prepared = await ArchiveEntryMaterialization.CreatePreviewAsync(
            AssetBrowserCatalog.FromArchive(source), entry.Reference, 2, bytes.Length, cancellationToken: token))
        {
            path = prepared.FilePath;
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path, token));
            var result = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(path, 2,
                maximumImageBytes: bytes.Length), token);
            var image = Assert.IsType<CanvasImage>(result.Image);
            Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 0, 255, 255 }, image.Rgba);
            Assert.Equal(0, source.ActiveStreams);
        }
        Assert.False(File.Exists(path));
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
        Assert.Single(source.Opened);
        Assert.False(source.Disposed);
    }

    /// <summary>WAVE and unknown media bypass image limits and replay every byte after the captured prefix.</summary>
    /// <param name="wave">Whether portable WAVE inspection or the existing native media callback owns admission.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MediaRetainsExactPrefixAndTailWithoutImageLimit(bool wave)
    {
        var bytes = wave ? WavePcmFixture.Create(new byte[2048]) : new byte[2048];
        if (!wave) "unknown native codec"u8.CopyTo(bytes);
        await using var source = new ArchiveModelTestSource { ForwardOnly = true };
        var entry = source.Add("", "misleading.png", bytes);
        var token = TestContext.Current.CancellationToken;
        var nativeCalls = 0;
        await using (var prepared = await ArchiveEntryMaterialization.CreatePreviewAsync(
            AssetBrowserCatalog.FromArchive(source), entry.Reference, 1, 1, cancellationToken: token))
        {
            Assert.Equal(bytes, await File.ReadAllBytesAsync(prepared.FilePath, token));
            var result = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(
                prepared.FilePath, 1, (_, cancellation) =>
                {
                    Assert.Equal(token, cancellation);
                    nativeCalls++;
                    return Task.FromResult(new MediaFileMetadata(TimeSpan.FromSeconds(1), 1, 0));
                }, maximumImageBytes: 1), token);
            Assert.Equal(wave, result.Wave);
            Assert.Equal(wave ? 0 : 1, nativeCalls);
            Assert.NotNull(result.MediaMetadata);
        }
        Assert.Single(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Cancellation after source opening closes its cursor without transferring source ownership or publishing output.</summary>
    [Fact]
    public async Task CanceledAdmissionClosesTheSingleOriginalCursor()
    {
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await using var source = new ArchiveModelTestSource { ForwardOnly = true, OnOpened = _ => canceled.Cancel() };
        var entry = source.Add("", "image.bmp", CabinetThumbnailImages.Bmp());
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ArchiveEntryMaterialization.CreatePreviewAsync(AssetBrowserCatalog.FromArchive(source), entry.Reference,
                4, cancellationToken: canceled.Token));
        Assert.Equal(canceled.Token, failure.CancellationToken);
        Assert.Single(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }

    /// <summary>Prefix replay retains Shared's exact-length contract for a truncated or extended forward-only payload.</summary>
    /// <param name="extra">Whether actual bytes exceed the captured extent instead of ending too soon.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrefixReplayDoesNotRelaxExactLength(bool extra)
    {
        await using var source = new ArchiveModelTestSource { ForwardOnly = true };
        var bytes = new byte[1024];
        var entry = source.Add("", "unknown.dat", bytes, extra ? 1023 : 1025);
        var preparing = ArchiveEntryMaterialization.CreatePreviewAsync(AssetBrowserCatalog.FromArchive(source),
            entry.Reference, 1, cancellationToken: TestContext.Current.CancellationToken);
        if (extra) await Assert.ThrowsAsync<InvalidDataException>(() => preparing);
        else await Assert.ThrowsAsync<EndOfStreamException>(() => preparing);
        Assert.Single(source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }
}
