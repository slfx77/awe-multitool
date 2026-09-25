using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Exercises filename-only type filtering with real cabinet identities and independent export checks.</summary>
public sealed class CabinetAssetTypeFilterTests
{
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
