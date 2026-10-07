using AweMultitool.Core.Browsing;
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
