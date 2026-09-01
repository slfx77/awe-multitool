using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class GrannyTextureExporterTests
{
    [Fact]
    public void DocumentTexturesKeepTheirOrdinalsAndWriteToSafePngPaths()
    {
        var png = ImageWriter.WritePngToMemory(1, 1, [255, 0, 0, 255]);
        var document = new ModelDocument { Name = "person" };
        document.Textures.Add(new ModelTexture
        {
            Name = @"D:\artist\surface.bmp",
            Width = 1,
            Height = 1,
            PngBytes = png,
        });
        document.Textures.Add(new ModelTexture
        {
            Name = "surface.bmp",
            Width = 1,
            Height = 1,
            PngBytes = png,
        });

        var items = GrannyTextureExporter.FromDocument(document);

        Assert.Equal([1, 2], items.Select(item => item.Ordinal));
        Assert.All(items, item => Assert.Equal(GrannyTextureExportKind.Decoded, item.Kind));

        var outputRoot = Path.Combine(
            Path.GetTempPath(), $"awe-granny-textures-{Guid.NewGuid():N}");
        try
        {
            var relativeModel = Path.Combine("Models", "person.grn");
            var outputs = items.Select(item =>
                GrannyTextureExporter.Write(item, outputRoot, relativeModel)).ToArray();

            Assert.Equal(
                [
                    Path.Combine(outputRoot, "Models", "person", "1-surface.png"),
                    Path.Combine(outputRoot, "Models", "person", "2-surface.png"),
                ],
                outputs);
            Assert.All(outputs, path => Assert.True(ImageWriter.IsPng(File.ReadAllBytes(path))));
        }
        finally
        {
            if (Directory.Exists(outputRoot))
            {
                Directory.Delete(outputRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void WriterRejectsSkippedTextureSlots()
    {
        var item = new GrannyTextureExportItem(
            Ordinal: 1,
            SourceName: @"D:\artist\surface.bmp",
            Encoding: 3,
            Kind: GrannyTextureExportKind.ProprietaryBink,
            Texture: null);

        Assert.Throws<ArgumentException>(() => GrannyTextureExporter.Write(
            item, Path.GetTempPath(), "model.gr2"));
    }
}
