using AweMultitool.Core.Browsing;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Exercises filename-only type filtering with real cabinet identities and independent export checks.</summary>
public sealed class CabinetAssetTypeFilterTests
{
    /// <summary>Animated PNG occurrences remain visible as images without decoding or losing hidden export checks.</summary>
    /// <returns>Completion after the real cabinet catalog is filtered and its original identities are restored.</returns>
    [Fact]
    public async Task AnimatedPngFilteringRetainsImageOccurrencesAndIndependentChecks()
    {
        using var fixture = new CabinetFixture(("same.apng", [1], false), ("same.ApNg", [2], false),
            ("surface.DDS", [3], false), ("unknown", [4], false));
        File.Delete(fixture.Volume);
        var source = new InstallShieldAssetSource(fixture.Header);
        await using var session = new BrowserSession();
        await session.ReplaceAsync(source, TestContext.Current.CancellationToken);
        var snapshot = session.Current!;
        var checks = new AssetCheckSelection<ArchiveCatalogEntry>(snapshot, source.Catalog,
            static _ => [], static entry => entry.Reference);
        checks.SetChecked(snapshot, source.Catalog[1], true);
        checks.SetChecked(snapshot, source.Catalog[2], true);
        var captured = checks.CaptureSelected(snapshot);
        Assert.Equal(2, captured.Count);

        var types = new BrowserTypeFilterSelection();
        types.ReplaceOptions(ArchiveAssetTypeHints.CreateOptions(source.Catalog), resetSelection: true);
        Assert.Equal(2, types.Options.Single(option => option.Id == "Image").Count);
        Assert.Equal(1, types.Options.Single(option => option.Id == "Texture").Count);
        Assert.Equal(1, types.Options.Single(option => option.Id == "Other").Count);
        types.SelectAll(false);
        types.SetSelected("Image", true);
        using var browser = new BrowserFilterController<ArchiveCatalogEntry>(static entry => [entry.OriginalPath]);
        browser.ReplaceItems(source.Catalog);
        browser.SetFilter(string.Empty, entry => types.IsSelected(ArchiveAssetTypeHints.GetKindId(entry)));
        Assert.Equal([source.Catalog[0], source.Catalog[1]], browser.VisibleItems);
        Assert.Equal(captured, checks.CaptureSelected(snapshot));

        types.SelectAll(true);
        browser.SetFilter(string.Empty, entry => types.IsSelected(ArchiveAssetTypeHints.GetKindId(entry)));
        Assert.Equal(source.Catalog, browser.VisibleItems);
        Assert.Equal(captured, checks.CaptureSelected(snapshot));
        Assert.Equal(["same.apng", "same.ApNg", "surface.DDS", "unknown"],
            source.Catalog.Select(entry => entry.OriginalPath));
    }

    /// <summary>Asset tabs narrow one retained catalog without changing another tab's type choices.</summary>
    [Fact]
    public async Task AssetViewsShareRecordsAndKeepIndependentTypeChoices()
    {
        using var fixture = new CabinetFixture(("actor.gr2", [1], false), ("skin.dds", [2], false),
            ("frame.png", [3], false), ("voice.wav", [4], false), ("readme.txt", [5], false));
        File.Delete(fixture.Volume);
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var views = new ArchiveAssetViews();
        views.SetEntries(source.Catalog, newSource: true);
        views.Types.SetSelected("Model", false);
        views.Select("Models");
        Assert.Equal("Model", Assert.Single(views.Types.SelectedIds));
        views.Select("Textures");
        Assert.Equal(["Image", "Texture"], views.Types.SelectedIds.Order(StringComparer.Ordinal));
        views.Types.SetSelected("Image", false);
        views.Select("Audio");
        Assert.Equal("Audio", Assert.Single(views.Types.SelectedIds));
        views.Select("Files");
        Assert.False(views.Types.IsSelected("Model"));
        Assert.True(views.Types.IsSelected("Image"));
        Assert.True(views.Types.IsSelected("Text"));
        views.Select("Textures");
        Assert.Equal("Texture", Assert.Single(views.Types.SelectedIds));
        views.SetEntries(source.Catalog, newSource: true);
        Assert.True(views.Types.IsSelected("Image"));
        views.Select("Files");
        Assert.True(views.Types.IsSelected("Model"));
    }

    /// <summary>A mixed OMT opens from a type tab without entering the type's visible export selection.</summary>
    [Fact]
    public async Task CabinetOmtNavigationSeparatesExportableMembersFromTheOuterFile()
    {
        var token = TestContext.Current.CancellationToken;
        using var omt = new OmtAssetSourceFixture(("Canv", 7, "skin", [1]), ("Wave", 8, "voice", [2]));
        var packed = await File.ReadAllBytesAsync(omt.FilePath, token);
        using var fixture = new CabinetFixture(("mixed.OmT", packed, true));
        await using var browser = new BrowserSession();
        await browser.ReplaceAsync(new InstallShieldAssetSource(fixture.Header, token), token);
        var cabinet = new CabinetOmtCatalog(browser.Current!);
        var outer = Assert.Single(cabinet.Entries);
        var action = ArchiveAssetViews.OmtAction(outer, cabinet);
        Assert.Equal(OmtBrowserAction.OpenContainer, action);
        var views = new ArchiveAssetViews();
        views.SetEntries(cabinet.Entries, newSource: true);
        Assert.True(views.Types.IsSelected("Archive"));
        Assert.False(views.IncludesOmtAction(action, includeFolders: true));

        foreach (var view in new[] { "Models", "Audio", "Textures" })
        {
            views.Select(view);
            Assert.True(views.IncludesOmtAction(action, includeFolders: true));
            Assert.False(views.IncludesOmtAction(action, includeFolders: false));
            Assert.False(views.Types.IsSelected(ArchiveAssetTypeHints.GetKindId(outer)));
        }

        var children = await cabinet.OpenContainerAsync(outer, token);
        views.SetEntries(cabinet.Entries, newSource: false);
        cabinet.CheckVisible(cabinet.Entries.Where(entry => views.Types.IsSelected(ArchiveAssetTypeHints.GetKindId(entry))));
        Assert.Equal(children.Single(entry => entry.OmtEntry?.Type == "Canv").Reference,
            Assert.Single(cabinet.CaptureChecked()));
        views.Select("Files");
        Assert.True(views.Types.IsSelected("Archive"));
        Assert.False(cabinet.IsChecked(outer));
        cabinet.SetChecked(outer, true);
        Assert.True(cabinet.IsChecked(outer));
    }

    /// <summary>Loose OMT files reach Models' shape picker without changing their Files classification.</summary>
    [Fact]
    public async Task LooseOmtOffersOnlyTheShapePickerInModels()
    {
        var token = TestContext.Current.CancellationToken;
        using var omt = new OmtAssetSourceFixture(("3DSh", 12, "shape", [1]), ("Wave", 7, "voice", [2]));
        await File.WriteAllBytesAsync(Path.Combine(omt.Root, "other.zip"), new byte[] { 1 }, token);
        await using var source = new FolderAssetSource(omt.Root);
        var catalog = await AssetBrowserCatalog.CreateFolderAsync(source, token);
        var views = new ArchiveAssetViews();
        views.SetEntries(catalog.Catalog, newSource: true);
        var entry = catalog.Catalog.Single(item => item.OriginalPath == "source.omt");
        var action = ArchiveAssetViews.OmtAction(entry, null);
        Assert.Equal(OmtBrowserAction.ChooseShape, action);
        Assert.True(ArchiveAssetTypeHints.RequiresModelCompanions(entry));
        Assert.Equal("Archive", ArchiveAssetTypeHints.GetKindId(entry));
        Assert.False(views.IncludesOmtAction(action, includeFolders: true));
        views.Select("Models");
        Assert.True(views.IncludesOmtAction(action, includeFolders: false));
        Assert.False(views.Types.IsSelected("Archive"));
        Assert.Equal(1, Assert.Single(views.Types.Options).Count);
        var discovered = await ArchiveModelShapeDiscovery.ListAsync(catalog, entry.Reference, token);
        Assert.Single(discovered.Shapes);
        views.Types.SelectAll(false);
        Assert.False(views.IncludesOmtAction(action, includeFolders: true));
        var zip = catalog.Catalog.Single(item => item.OriginalPath == "other.zip");
        Assert.Equal(OmtBrowserAction.None, ArchiveAssetViews.OmtAction(zip, null));
        views.Select("Textures");
        Assert.False(views.IncludesOmtAction(action, includeFolders: true));
        views.Select("Audio");
        Assert.False(views.IncludesOmtAction(action, includeFolders: true));
    }

    /// <summary>Model hints retain Granny entries and send only companion-dependent formats to source-aware preparation.</summary>
    [Fact]
    public async Task ModelHintsDoNotDiscardCompanionRequirementsOrReadPayloads()
    {
        using var fixture = new CabinetFixture(("actor.AsE", [1], false), ("actor.GrN", [2], false),
            ("actor.gR2", [3], false), ("actor.GLB", [4], false), ("unknown", [5], false));
        File.Delete(fixture.Volume);
        await using var source = new InstallShieldAssetSource(fixture.Header);
        Assert.Equal(4, ArchiveAssetTypeHints.CreateOptions(source.Catalog).Single(option => option.Id == "Model").Count);
        Assert.All(source.Catalog.Take(3), entry => Assert.True(ArchiveAssetTypeHints.RequiresModelCompanions(entry)));
        Assert.All(source.Catalog.Skip(3), entry => Assert.False(ArchiveAssetTypeHints.RequiresModelCompanions(entry)));
    }

    /// <summary>Missing payloads and duplicate names do not prevent filtering or discard hidden export checks.</summary>
    [Fact]
    public async Task FilteringMissingPayloadsPreservesDuplicateExportIdentities()
    {
        using var fixture = new CabinetFixture(("same.WaV", [1], false), ("same.WaV", [2], false),
            ("intro.ViD", [3], false), ("unknown", [4], false));
        File.Delete(fixture.Volume);
        var source = new InstallShieldAssetSource(fixture.Header);
        await using var session = new BrowserSession();
        await session.ReplaceAsync(source, TestContext.Current.CancellationToken);
        var snapshot = session.Current!;
        var checks = new AssetCheckSelection<ArchiveCatalogEntry>(snapshot, source.Catalog,
            static _ => [], static entry => entry.Reference);
        checks.SetChecked(snapshot, source.Catalog[0], true);
        checks.SetChecked(snapshot, source.Catalog[1], true);
        var captured = checks.CaptureSelected(snapshot);
        Assert.Equal(2, captured.Count);

        var types = new BrowserTypeFilterSelection();
        types.ReplaceOptions(ArchiveAssetTypeHints.CreateOptions(source.Catalog), resetSelection: true);
        Assert.Equal(2, types.Options.Single(option => option.Id == "Audio").Count);
        Assert.Equal(3, types.Options.Count);
        using var browser = new BrowserFilterController<ArchiveCatalogEntry>(static entry => [entry.OriginalPath]);
        browser.ReplaceItems(source.Catalog);
        types.SetSelected("Audio", false);
        browser.SetFilter(string.Empty, entry => types.IsSelected(ArchiveAssetTypeHints.GetKindId(entry.OriginalPath)));
        Assert.Equal([source.Catalog[2], source.Catalog[3]], browser.VisibleItems);
        Assert.Equal(captured, checks.CaptureSelected(snapshot));

        types.SelectAll(false);
        browser.SetFilter(string.Empty, entry => types.IsSelected(ArchiveAssetTypeHints.GetKindId(entry.OriginalPath)));
        Assert.Empty(browser.VisibleItems);
        Assert.Equal(captured, checks.CaptureSelected(snapshot));
        types.SelectAll(true);
        browser.SetFilter(string.Empty, entry => types.IsSelected(ArchiveAssetTypeHints.GetKindId(entry.OriginalPath)));
        Assert.Equal(source.Catalog, browser.VisibleItems);
        Assert.Equal(captured, checks.CaptureSelected(snapshot));
    }
}
