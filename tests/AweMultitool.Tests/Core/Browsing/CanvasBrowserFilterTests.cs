using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Checks canvas field adaptation and shared filtering without decoding files or using WinUI.</summary>
public sealed class CanvasBrowserFilterTests
{
    /// <summary>Finds the exact source occurrence through each formerly inline searchable field.</summary>
    /// <param name="query">A case-insensitive substring in one field of the selected fixture.</param>
    [Theory]
    [InlineData("face.PNG")]
    [InlineData("LEVEL-A")]
    [InlineData("portrait-folder")]
    [InlineData("1729")]
    [InlineData("0xABCD")]
    public void SearchUsesEveryCanvasField(string query)
    {
        var target = Make("face.png") with
        {
            SourcePath = "level-a/textures.omt",
            RelativeDirectory = "portrait-folder",
            ChunkId = 1729,
            Offset = 0xABCD
        };
        var other = Make("different.png");
        using var browser = CreateBrowser();
        browser.ReplaceItems([other, target]);
        browser.SetFilter(query);
        Assert.Same(target, Assert.Single(browser.VisibleItems));
    }

    /// <summary>Preserves distinct equal-named occurrences and source order through the shared controller.</summary>
    [Fact]
    public void DuplicateNamesRetainTheirOccurrences()
    {
        var first = Make("face.png") with { Offset = 80 };
        var second = first with { Offset = 160 };
        using var browser = CreateBrowser();
        browser.ReplaceItems([first, second]);
        browser.SetFilter("FACE");
        Assert.Collection(browser.VisibleItems,
            item => Assert.Same(first, item), item => Assert.Same(second, item));
        browser.SetFilter("0xA0");
        Assert.Same(second, Assert.Single(browser.VisibleItems));
    }

    /// <summary>Combines search and all canvas header constraints, rejecting same-name decoys and unknown headers.</summary>
    [Fact]
    public void SearchAndHeaderFiltersApplyTogether()
    {
        var target = Make("portrait.png", 32, 96, 32, TransparencyKind.AlphaChannel);
        var wrongSize = Make("portrait.png", 32, 129, 32, TransparencyKind.AlphaChannel);
        var wrongDepth = Make("portrait.png", 32, 96, 24, TransparencyKind.AlphaChannel);
        var opaque = Make("portrait.png", 32, 96, 32, TransparencyKind.None);
        var unknown = Make("portrait.png") with { Info = null };
        var wrongName = target with { Name = "landscape.png" };
        using var browser = CreateBrowser();
        browser.ReplaceItems([wrongSize, target, wrongDepth, opaque, unknown, wrongName]);
        browser.SetFilter("portrait", reference => CanvasBrowserFilter.Matches(reference, 4, 2, true));
        Assert.Same(target, Assert.Single(browser.VisibleItems));
    }

    /// <summary>Checks the two inclusive longest-edge boundaries independently of image orientation.</summary>
    /// <param name="width">The declared horizontal size.</param>
    /// <param name="height">The declared vertical size.</param>
    /// <param name="matchingSelection">The only matching restricted size category.</param>
    [Theory]
    [InlineData(8, 16, 1)]
    [InlineData(16, 8, 1)]
    [InlineData(8, 17, 2)]
    [InlineData(128, 8, 2)]
    [InlineData(8, 129, 3)]
    public void SizeBoundariesUseLongestEdge(int width, int height, int matchingSelection)
    {
        var reference = Make("sized.png", width, height);
        Assert.True(CanvasBrowserFilter.Matches(reference, 0, 0, false));
        for (var selection = 1; selection <= 3; selection++)
            Assert.Equal(selection == matchingSelection, CanvasBrowserFilter.Matches(reference, 0, selection, false));
    }

    /// <summary>Preserves all four declared depths, including loose 24-bit sources.</summary>
    /// <param name="depth">A supported declared bit depth.</param>
    /// <param name="selection">Its existing selector index.</param>
    [Theory]
    [InlineData(8, 1)]
    [InlineData(16, 2)]
    [InlineData(24, 3)]
    [InlineData(32, 4)]
    public void DepthFiltersRetainLooseAndContainerHeaders(int depth, int selection)
    {
        var reference = Make("depth.png", depth: depth);
        Assert.True(CanvasBrowserFilter.Matches(reference, selection, 0, false));
        Assert.True(CanvasBrowserFilter.Matches(reference with { Origin = CanvasOrigin.LooseFile }, selection, 0, false));
        Assert.False(CanvasBrowserFilter.Matches(reference with { Info = null }, selection, 0, false));
    }

    /// <summary>Keeps missing metadata explicit and retains both supported transparency mechanisms.</summary>
    [Fact]
    public void UnknownHeadersAndTransparencyAreNotInvented()
    {
        var unknown = Make("unknown") with { Info = null };
        Assert.True(CanvasBrowserFilter.Matches(unknown, 0, 0, false));
        Assert.False(CanvasBrowserFilter.Matches(unknown, 0, 1, false));
        Assert.False(CanvasBrowserFilter.Matches(unknown, 0, 0, true));
        Assert.True(CanvasBrowserFilter.Matches(Make("key", transparency: TransparencyKind.ColorKey), 0, 0, true));
        Assert.True(CanvasBrowserFilter.Matches(Make("alpha", transparency: TransparencyKind.AlphaChannel), 0, 0, true));
        Assert.False(CanvasBrowserFilter.Matches(Make("opaque"), 0, 0, true));
    }

    /// <summary>Builds the same shared projection used by the GUI with only the application-owned field adapter.</summary>
    /// <returns>A controller borrowing its synthetic canvas references.</returns>
    private static BrowserFilterController<CanvasRef> CreateBrowser() =>
        new(reference => CanvasBrowserFilter.SearchFields(reference, reference.Name));

    /// <summary>Creates declared metadata whose non-existent source path proves these checks require no source reads.</summary>
    /// <param name="name">The authored entry name.</param>
    /// <param name="width">The declared width.</param>
    /// <param name="height">The declared height.</param>
    /// <param name="depth">The declared bit depth.</param>
    /// <param name="transparency">The declared transparency mechanism.</param>
    /// <returns>An immutable occurrence for adapter and projection checks.</returns>
    private static CanvasRef Make(string name, int width = 8, int height = 8, int depth = 8,
        TransparencyKind transparency = TransparencyKind.None) => new()
        {
            Origin = CanvasOrigin.LiveChunk,
            SourcePath = "never-opened.omt",
            Name = name,
            Info = new CanvasInfo(width, height, depth, transparency)
        };
}
