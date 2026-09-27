using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Omt;

namespace AweMultitool.Tests.Core.Formats.Canvas;

/// <summary>
///     Acceptance gates for the catalogue that both the CLI and the Textures tab list from.
/// </summary>
public sealed class CanvasCatalogTests(TestPaths paths)
{
    private const int ExpectedCanvases = 1614;
    private const int ExpectedContainers = 58;
    private const int ExpectedFontGlyphs = 131;
    private const int ExpectedLooseFiles = 128;

    /// <summary>
    ///     The scan must cover the whole install, not just <c>omt/</c>. An earlier census of this corpus
    ///     reported 1483 canvases in 57 files by missing <c>alpha.omt</c> in the payload root — which is
    ///     the entire bitmap font.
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
    ///     Header facts must be readable for every canvas without decoding, and must agree with what a
    ///     full decode reports. This is what lets a gallery caption and filter 1614 images cheaply.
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

                var image = new OmtTextureSource(file, data).Decode(item);
                Assert.Equal(image.Width, item.Info!.Width);
                Assert.Equal(image.Height, item.Info.Height);
                Assert.Equal(image.Depth, item.Info.Depth);
                checkedCanvases++;
            }
        }

        Assert.Equal(ExpectedCanvases, checkedCanvases);
    }

    /// <summary>
    ///     The palette kind must be recorded rather than discarded — it is the one detail a browser can
    ///     show about the 12 indexed canvases, and it distinguishes them from the 1602 that have none.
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

                // A container-backed canvas always carries its storage facts; only a loose file,
                // which this sweep never sees, leaves them absent.
                var omt = Assert.IsType<OmtCanvasInfo>(info.Omt);

                if (omt.PaletteKind == "none")
                {
                    Assert.Equal(0, omt.PaletteEntries);
                    continue;
                }

                palettised++;
                Assert.Equal(8, info.Depth);
                Assert.Equal("OPa2", omt.PaletteKind);
                Assert.True(omt.PaletteEntries > 0);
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
            var image = LooseTextureSource.Instance.Decode(item);
            Assert.Equal(image.Width * image.Height * 4, image.Rgba.Length);
            Assert.Equal(image.Width, item.Info!.Width);
            Assert.Equal(image.Height, item.Info.Height);
        }
    }

    /// <summary>
    ///     A loose file reports the depth it really has, rather than the zero it used to fake.
    /// </summary>
    /// <remarks>
    ///     Faking the container's storage fields as zeros is what made the gallery's depth filter lie:
    ///     there was no way to tell a declared zero from an absent one, so every loose file matched only
    ///     "any depth".
    /// </remarks>
    [CorpusFact]
    public void EveryLooseFileReportsItsOwnDepthAndNoContainerFacts()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var loose = CanvasCatalog.Scan(paths.InstalledDir!).Single(source => source.IsLooseFiles);

        Assert.Equal(ExpectedLooseFiles, loose.Live.Count);
        Assert.All(loose.Live, item =>
        {
            Assert.NotNull(item.Info);
            Assert.True(item.Info!.Depth > 0, $"{item.Name} reported depth {item.Info.Depth}.");
            Assert.Null(item.Info.Omt);
        });
    }

    /// <summary>
    ///     A loose PNG reaches the model pipeline as its own bytes, with no decode and re-encode.
    /// </summary>
    /// <remarks>
    ///     The exception is <c>yokspy.png</c>, a Windows bitmap under a <c>.png</c> name, which has to be
    ///     re-encoded — and is the reason the format is sniffed rather than taken from the extension.
    /// </remarks>
    [CorpusFact]
    public void LoosePngsReachTheModelPipelineWithoutBeingReencoded()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var loose = CanvasCatalog.Scan(paths.InstalledDir!).Single(source => source.IsLooseFiles);
        var passedThrough = 0;
        var reencoded = new List<string>();

        foreach (var item in loose.Live)
        {
            var original = File.ReadAllBytes(item.SourcePath);
            if (LooseTextureSource.Instance.Encode(item, TestContext.Current.CancellationToken).Png.AsSpan().SequenceEqual(original))
            {
                passedThrough++;
            }
            else
            {
                reencoded.Add(Path.GetFileName(item.SourcePath));
            }
        }

        Assert.Equal(["yokspy.png"], reencoded);
        Assert.Equal(ExpectedLooseFiles - 1, passedThrough);
    }
}
