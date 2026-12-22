using System.Globalization;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Checks portable scene discovery and shared filtering without decoding scenes or loading a viewer.</summary>
public sealed class SceneBrowserFilterTests
{
    private static readonly string[] SearchQueries =
        ["STEM-TOKEN", "SOURCE-TOKEN", "RELATIVE-TOKEN", "Generation3", "3", "GENERATION 3", "ART-TOKEN"];

    /// <summary>All five extensions retain original paths, generation inference and case-insensitive path ordering.</summary>
    [Fact]
    public void CatalogPreservesExtensionsAndPathOrder()
    {
        using var directory = new ModelExportTestDirectory();
        var fifth = Write(directory.Root, Path.Combine("z", "fifth.sb5"));
        var fourth = Write(directory.Root, Path.Combine("B", "fourth.SB4"));
        var third = Write(directory.Root, Path.Combine("a", "third.StOo"));
        var second = Write(directory.Root, Path.Combine("a", "second.SCN3"));
        var first = Write(directory.Root, Path.Combine("a", "first.scn"));
        Write(directory.Root, "ignored.scn.backup");
        Write(directory.Root, "chapter.loc");
        Write(directory.Root, "image.omt");
        string[] expected = [first, second, third, fourth, fifth];
        var rows = SceneCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);
        Assert.Equal(expected, rows.Select(static row => row.Path));
        for (var index = 0; index < rows.Count; index++)
        {
            Assert.Equal(Path.GetRelativePath(directory.Root, expected[index]), rows[index].RelativePath);
            Assert.Equal(Path.GetFileNameWithoutExtension(expected[index]), rows[index].Stem);
            Assert.Equal(index < 3 ? SceneGeneration.Generation2 : SceneGeneration.Generation3, rows[index].Generation);
            Assert.Null(rows[index].ArtContainer);
        }
    }

    /// <summary>Only generation-two scenes bind existing companions in the case-insensitive direct Sceneart directory.</summary>
    [Fact]
    public void CatalogPreservesCompanionArtRules()
    {
        using var directory = new ModelExportTestDirectory();
        var art = Write(directory.Root, Path.Combine("sCeNeArT", "room.omt"));
        Write(directory.Root, Path.Combine("nested", "Sceneart", "missing.omt"));
        var first = Write(directory.Root, Path.Combine("one", "room.scn"));
        var repeated = Write(directory.Root, Path.Combine("two", "room.scn3"));
        var later = Write(directory.Root, Path.Combine("three", "room.sb4"));
        var missing = Write(directory.Root, "missing.stoo");
        var rows = SceneCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);
        Assert.Equal(4, rows.Count);
        Assert.Equal(art, Assert.Single(rows, row => row.Path == first).ArtContainer);
        Assert.Equal(art, Assert.Single(rows, row => row.Path == repeated).ArtContainer);
        Assert.Null(Assert.Single(rows, row => row.Path == later).ArtContainer);
        Assert.Null(Assert.Single(rows, row => row.Path == missing).ArtContainer);
    }

    /// <summary>A folder opened above the installation still binds each scene to the Sceneart of its own install.</summary>
    [Fact]
    public void CatalogFindsSceneArtBesideTheInstallBelowTheOpenedFolder()
    {
        using var directory = new ModelExportTestDirectory();
        var art = Write(directory.Root, Path.Combine("DATA1", "sceneart", "room.omt"));
        Write(directory.Root, Path.Combine("Other", "Sceneart", "hall.omt"));
        var scene = Write(directory.Root, Path.Combine("DATA1", "scenes", "room.scn"));
        var outside = Write(directory.Root, Path.Combine("Loose", "hall.scn"));
        var rows = SceneCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);
        Assert.Equal(art, Assert.Single(rows, row => row.Path == scene).ArtContainer);
        Assert.Null(Assert.Single(rows, row => row.Path == outside).ArtContainer);
    }

    /// <summary>Same-stem occurrences remain separate and current row references survive search and generation changes.</summary>
    [Fact]
    public void SharedFilterRetainsOccurrenceIdentityAndGenerationProjection()
    {
        using var directory = new ModelExportTestDirectory();
        Write(directory.Root, Path.Combine("c", "common.stoo"));
        Write(directory.Root, Path.Combine("b", "common.sb5"));
        Write(directory.Root, Path.Combine("a", "common.scn"));
        var rows = SceneCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);
        using var browser = new BrowserFilterController<SceneEntry>(SceneBrowserFilter.SearchFields);
        browser.ReplaceItems(rows);
        var visible = browser.VisibleItems;
        browser.SetFilter("COMMON", static row => row.Generation == SceneGeneration.Generation2);
        Assert.Collection(visible, row => Assert.Same(rows[0], row), row => Assert.Same(rows[2], row));
        browser.SetFilter("common", static row => row.Generation == SceneGeneration.Generation3);
        Assert.Same(rows[1], Assert.Single(visible));
        browser.SetFilter("generation 2", static row => row.Generation == SceneGeneration.Generation3);
        Assert.Empty(visible);
        browser.SetFilter("generation 3");
        Assert.Same(rows[1], Assert.Single(visible));
        browser.SetFilter(string.Empty);
        Assert.Equal(3, browser.SourceCount);
        Assert.Same(visible, browser.VisibleItems);
        Assert.Collection(visible, row => Assert.Same(rows[0], row), row => Assert.Same(rows[1], row), row => Assert.Same(rows[2], row));

        var replacement = SceneCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);
        browser.SetFilter("common", static row => row.Generation == SceneGeneration.Generation3);
        browser.ReplaceItems(replacement);
        Assert.Same(replacement[1], Assert.Single(visible));
        Assert.NotSame(rows[1], visible[0]);
    }

    /// <summary>Every search field is metadata-only, including optional art paths and invariant generation labels.</summary>
    [Fact]
    public void SearchFieldsExposeOriginalMetadataWithoutSourceReads()
    {
        var target = new SceneEntry
        {
            Stem = "stem-token",
            Path = "source-token.sb5",
            RelativePath = "relative-token.sb5",
            Generation = SceneGeneration.Generation3,
            ArtContainer = "art-token.omt"
        };
        var other = new SceneEntry
        {
            Stem = "other",
            Path = "other.scn",
            RelativePath = "other.scn",
            Generation = SceneGeneration.Generation2
        };
        using var browser = new BrowserFilterController<SceneEntry>(SceneBrowserFilter.SearchFields);
        browser.ReplaceItems([other, target]);
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            foreach (var query in SearchQueries)
            {
                browser.SetFilter(query);
                Assert.Same(target, Assert.Single(browser.VisibleItems));
            }
            Assert.Contains("3", SceneBrowserFilter.SearchFields(target));
            Assert.Contains("generation 3", SceneBrowserFilter.SearchFields(target));
            browser.SetFilter("generation 2");
            Assert.Same(other, Assert.Single(browser.VisibleItems));
        }
        finally { CultureInfo.CurrentCulture = previousCulture; }
    }

    /// <summary>Cancellation is observed even before an empty or absent root, whose uncanceled scans still return no rows.</summary>
    [Fact]
    public void CatalogCancellationIncludesMissingEmptyAndPopulatedRoots()
    {
        using var directory = new ModelExportTestDirectory();
        var canceled = new CancellationToken(canceled: true);
        var missing = Assert.Throws<OperationCanceledException>(() => SceneCatalog.Scan(directory.Root, canceled));
        Assert.Equal(canceled, missing.CancellationToken);
        Assert.Empty(SceneCatalog.Scan(directory.Root, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(directory.Root));
        Directory.CreateDirectory(directory.Root);
        var empty = Assert.Throws<OperationCanceledException>(() => SceneCatalog.Scan(directory.Root, canceled));
        Assert.Equal(canceled, empty.CancellationToken);
        Assert.Empty(SceneCatalog.Scan(directory.Root, TestContext.Current.CancellationToken));
        Write(directory.Root, "present.scn");
        var populated = Assert.Throws<OperationCanceledException>(() => SceneCatalog.Scan(directory.Root, canceled));
        Assert.Equal(canceled, populated.CancellationToken);
        Assert.Single(SceneCatalog.Scan(directory.Root, TestContext.Current.CancellationToken));
    }

    /// <summary>Chapter discovery retains its original extension matching, path order and missing-root result.</summary>
    [Fact]
    public void ChapterCatalogKeepsItsExistingContract()
    {
        using var directory = new ModelExportTestDirectory();
        Assert.Empty(SceneCatalog.ScanChapters(directory.Root, TestContext.Current.CancellationToken));
        var second = Write(directory.Root, Path.Combine("z", "chapter.loc"));
        var first = Write(directory.Root, Path.Combine("a", "chapter.LOC"));
        Write(directory.Root, "chapter.loc.old");
        Write(directory.Root, "scene.scn");
        string[] expected = [first, second];
        Assert.Equal(expected, SceneCatalog.ScanChapters(directory.Root, TestContext.Current.CancellationToken));
    }

    /// <summary>Creates a path with an intentionally invalid payload so catalog tests prove they inspect filenames only.</summary>
    /// <param name="root">The isolated temporary source root.</param>
    /// <param name="relativePath">The exact relative filename, including case and subdirectories.</param>
    /// <returns>The original absolute fixture path.</returns>
    private static string Write(string root, string relativePath)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "metadata-only fixture");
        return path;
    }
}
