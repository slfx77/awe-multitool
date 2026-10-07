using System.Buffers.Binary;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks captured Files image exports independently of preview and original-entry lifetimes.</summary>
public sealed class ArchiveDisplayedImageExportTests
{
    /// <summary>Exports the authored later frame or mip after both the prepared input and original source retire.</summary>
    /// <param name="authoredMip">Selects a stored DDS mip instead of the later GIF frame.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelectedPixelsSurvivePreparedInputAndSourceRetirement(bool authoredMip)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        using var output = new ModelExportTestDirectory();
        var sourcePath = Path.Combine(directory.Root, "portraits", "face.image");
        Directory.CreateDirectory(Path.GetDirectoryName(sourcePath)!);
        await File.WriteAllBytesAsync(sourcePath, authoredMip ? AuthoredMipChain() : CabinetThumbnailImages.Gif(), token);
        await using var source = new FolderAssetSource(directory.Root);
        var catalog = await AssetBrowserCatalog.CreateFolderAsync(source, token);
        var entry = Assert.Single(catalog.Catalog);
        var frame = authoredMip ? 0 : 1;
        var mip = authoredMip ? 1 : 0;
        CanvasImage image;
        string preparedPath;
        await using (var prepared = await ArchiveEntryMaterialization.CreateAsync(catalog, entry.Reference, token))
        {
            preparedPath = prepared.FilePath;
            var preview = await AweOperations.PrepareArchivePreviewAsync(
                new ArchivePreviewRequest(preparedPath, 16, mipLevel: mip, frameIndex: frame), token);
            image = Assert.IsType<CanvasImage>(preview.Image);
            Assert.Equal(frame, preview.FrameIndex);
            Assert.Equal(mip, preview.Level);
        }
        var expected = new CanvasImage(1, 1, 32, authoredMip ? [17, 34, 51, 128] : [0, 0, 255, 255]);
        Assert.Equal(expected.Rgba, image.Rgba);
        var request = new PreparedImageExportRequest(image,
            TextureExportOperation.SubresourceName(entry.ExportPath, frame, mip), output.Root);
        await source.DisposeAsync();
        File.Delete(sourcePath);

        Assert.True(await new TextureExportOperation().ExecuteAsync(request, token));

        var destination = Path.Combine(output.Root, "portraits", $"face.image.frame-{frame}.mip-{mip}.png");
        AssertPixels(destination, expected);
        Assert.Equal(expected.Rgba, image.Rgba);
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(output.Root, "*", SearchOption.AllDirectories)));
        Assert.False(File.Exists(preparedPath));
        Assert.False(File.Exists(sourcePath));
        Assert.Equal("portraits/face.image", entry.ExportPath);
    }

    /// <summary>Duplicate archive occurrences retain the complete catalog's safe relative names and exact raw exports.</summary>
    [Fact]
    public async Task DuplicateCatalogPathsKeepCapturedPixelsAndOriginalBytesSeparate()
    {
        var token = TestContext.Current.CancellationToken;
        byte[][] payloads = [CabinetThumbnailImages.Gif(), CabinetThumbnailImages.Bmp()];
        using var fixture = new OmtAssetSourceFixture(
            ("DATA", 1, "portraits/same.gif", payloads[0]),
            ("DATA", 2, "portraits/same.gif", payloads[1]));
        using var output = new ModelExportTestDirectory();
        await using var source = new OmtAssetSource(fixture.FilePath, token);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var entries = catalog.Catalog.ToArray();
        Assert.Equal(2, entries.Length);
        Assert.NotEqual(entries[0].Reference, entries[1].Reference);
        Assert.Equal(entries[0].OriginalPath, entries[1].OriginalPath);
        Assert.NotEqual(entries[0].ExportPath, entries[1].ExportPath);
        var requests = new PreparedImageExportRequest[entries.Length];
        var rawPaths = new string[entries.Length];
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            await using var prepared = await ArchiveEntryMaterialization.CreateAsync(catalog, entry.Reference, token);
            var preview = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(prepared.FilePath, 16), token);
            requests[index] = new PreparedImageExportRequest(Assert.IsType<CanvasImage>(preview.Image),
                TextureExportOperation.SubresourceName(entry.ExportPath, 0, 0), output.Root);
            rawPaths[index] = (await ArchiveExportService.ExportAsync(catalog, entry.Reference, output.Root, token)).OutputPath;
        }
        await source.DisposeAsync();
        using var exclusive = File.Open(fixture.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var operation = new TextureExportOperation();

        foreach (var request in requests) Assert.True(await operation.ExecuteAsync(request, token));

        AssertPixels(rawPaths[0] + ".frame-0.mip-0.png", new CanvasImage(1, 1, 32, [255, 0, 0, 255]));
        AssertPixels(rawPaths[1] + ".frame-0.mip-0.png", new CanvasImage(2, 1, 32, [255, 0, 0, 255, 0, 0, 255, 255]));
        for (var index = 0; index < entries.Length; index++)
        {
            Assert.Same(entries[index], catalog.Catalog[index]);
            Assert.Equal(payloads[index], await File.ReadAllBytesAsync(rawPaths[index], token));
            Assert.Equal(Path.GetFullPath(Path.Combine(output.Root, entries[index].ExportPath)), rawPaths[index]);
        }
        Assert.Equal(4, Directory.GetFiles(output.Root, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Cancellation preserves the previously committed PNG and reports the independent export token.</summary>
    [Fact]
    public async Task PreCanceledExportPreservesCompletedOutput()
    {
        var token = TestContext.Current.CancellationToken;
        using var output = new ModelExportTestDirectory();
        var original = new CanvasImage(2, 1, 32, [17, 34, 51, 0, 71, 81, 91, 128]);
        var request = new PreparedImageExportRequest(original, "nested/face.gif.frame-1.mip-0", output.Root);
        var operation = new TextureExportOperation();
        Assert.True(await operation.ExecuteAsync(request, token));
        var path = Path.Combine(output.Root, "nested", "face.gif.frame-1.mip-0.png");
        var previous = await File.ReadAllBytesAsync(path, token);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancellation.CancelAsync();

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.ExecuteAsync(
            request with { Image = new CanvasImage(1, 1, 32, [255, 0, 0, 255]) }, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(previous, await File.ReadAllBytesAsync(path, token));
        AssertPixels(path, original);
        Assert.Equal(path, Assert.Single(Directory.GetFiles(output.Root, "*", SearchOption.AllDirectories)));
    }

    /// <summary>Invalid captured pixels cannot replace completed files or leave staged output behind.</summary>
    [Fact]
    public async Task InvalidCapturedPixelsPreservePriorPublication()
    {
        var token = TestContext.Current.CancellationToken;
        using var output = new ModelExportTestDirectory();
        var original = new CanvasImage(1, 1, 32, [17, 34, 51, 128]);
        var request = new PreparedImageExportRequest(original, "face.dds.frame-0.mip-1", output.Root);
        var operation = new TextureExportOperation();
        Assert.True(await operation.ExecuteAsync(request, token));
        var path = Path.Combine(output.Root, "face.dds.frame-0.mip-1.png");
        var previous = await File.ReadAllBytesAsync(path, token);
        byte[] invalid = [99];

        await Assert.ThrowsAsync<ArgumentException>(() => operation.ExecuteAsync(
            request with { Image = new CanvasImage(1, 1, 32, invalid) }, token));

        Assert.Equal(previous, await File.ReadAllBytesAsync(path, token));
        AssertPixels(path, original);
        Assert.Equal((byte)99, Assert.Single(invalid));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(output.Root, "*", SearchOption.AllDirectories)));
    }

    /// <summary>Authors a red base and an independently colored translucent mip without deriving either from the other.</summary>
    /// <returns>A two-level uncompressed DDS with physically distinct stored pixels.</returns>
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

    /// <summary>Decodes committed PNG bytes and verifies dimensions and every authored RGBA channel.</summary>
    /// <param name="path">The exact expected published path.</param>
    /// <param name="expected">Independent source pixels, including RGB under transparent alpha.</param>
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
