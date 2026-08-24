using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Canvas;

/// <summary>
/// Acceptance gates for the catalogue that both the CLI and the Textures tab list from.
/// </summary>
public sealed class CanvasCatalogTests(TestPaths paths)
{
    private const int ExpectedCanvases = 1614;
    private const int ExpectedContainers = 58;
    private const int ExpectedFontGlyphs = 131;
    private const int ExpectedLooseFiles = 128;

    /// <summary>
    /// The scan must cover the whole install, not just <c>omt/</c>. An earlier census of this corpus
    /// reported 1483 canvases in 57 files by missing <c>alpha.omt</c> in the payload root — which is
    /// the entire bitmap font.
    /// </summary>
    [CorpusFact]
    public void ScanFindsEveryCanvasIncludingTheFontOutsideTheOmtDirectory()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var sources = CanvasCatalog.Scan(paths.InstalledDir!);
        var containers = sources.Where(source => !source.IsLooseFiles).ToList();

        Assert.Equal(ExpectedContainers, containers.Count);
        Assert.Equal(ExpectedCanvases, containers.Sum(source => source.Live.Count));

        var font = containers.SingleOrDefault(source =>
            string.Equals(Path.GetFileName(source.Path), "alpha.omt", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(font);
        Assert.Equal(ExpectedFontGlyphs, font.Live.Count);

        var loose = sources.SingleOrDefault(source => source.IsLooseFiles);
        Assert.NotNull(loose);
        Assert.Equal(ExpectedLooseFiles, loose.Live.Count);
    }

    /// <summary>
    /// Header facts must be readable for every canvas without decoding, and must agree with what a
    /// full decode reports. This is what lets a gallery caption and filter 1614 images cheaply.
    /// </summary>
    [CorpusFact]
    public void HeaderFactsAgreeWithAFullDecode()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var checkedCanvases = 0;

        foreach (var file in paths.OmtFiles)
        {
            var data = File.ReadAllBytes(file);
            if (!OmtFile.IsOmt(data))
            {
                continue;
            }

            foreach (var item in CanvasCatalog.ReadLive(file, data))
            {
                Assert.True(item.Info is not null, $"{item.Name} in {Path.GetFileName(file)} has no header facts.");

                var image = CanvasCatalog.Decode(item, data);
                Assert.Equal(image.Width, item.Info!.Width);
                Assert.Equal(image.Height, item.Info.Height);
                Assert.Equal(image.Depth, item.Info.Depth);
                checkedCanvases++;
            }
        }

        Assert.Equal(ExpectedCanvases, checkedCanvases);
    }

    /// <summary>
    /// The palette kind must be recorded rather than discarded — it is the one detail a browser can
    /// show about the 12 indexed canvases, and it distinguishes them from the 1602 that have none.
    /// </summary>
    [CorpusFact]
    public void OnlyTheIndexedCanvasesCarryAPalette()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var palettised = 0;

        foreach (var file in paths.OmtFiles)
        {
            var data = File.ReadAllBytes(file);
            if (!OmtFile.IsOmt(data))
            {
                continue;
            }

            foreach (var item in CanvasCatalog.ReadLive(file, data))
            {
                var info = item.Info!;
                if (info.PaletteKind == "none")
                {
                    Assert.Equal(0, info.PaletteEntries);
                    continue;
                }

                palettised++;
                Assert.Equal(8, info.Depth);
                Assert.Equal("OPa2", info.PaletteKind);
                Assert.True(info.PaletteEntries > 0);
            }
        }

        Assert.Equal(12, palettised);
    }

    [CorpusFact]
    public void EveryLooseFileDecodesToItsDeclaredSize()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var loose = CanvasCatalog.Scan(paths.InstalledDir!).Single(source => source.IsLooseFiles);

        foreach (var item in loose.Live)
        {
            var image = CanvasCatalog.DecodeLoose(item.SourcePath);
            Assert.Equal(image.Width * image.Height * 4, image.Rgba.Length);
            Assert.Equal(image.Width, item.Info!.Width);
            Assert.Equal(image.Height, item.Info.Height);
        }
    }
}
