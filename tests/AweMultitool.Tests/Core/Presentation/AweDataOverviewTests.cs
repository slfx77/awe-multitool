using AweMultitool.Core.Browsing;
using AweMultitool.Core.Presentation.Data;
using Slfx77.Multitool.Core.Presentation.DataTabs;

namespace AweMultitool.Tests.Core.Presentation;

public sealed class AweDataOverviewTests
{
    [Fact]
    public void FolderDataOffersOverviewThenRecordsAndEndsWithReports()
    {
        Assert.Equal([DataTabKeys.Overview, DataTabKeys.Records, DataTabKeys.Reports],
            AweDataTabPolicy.VisibleFor(archive: false));
        Assert.Equal([DataTabKeys.Overview, DataTabKeys.Records, DataTabKeys.Dialogue, DataTabKeys.Reports],
            AweDataTabPolicy.VisibleFor(archive: false, hasDialogue: true));
        Assert.Equal([DataTabKeys.Overview, DataTabKeys.Records, DataTabKeys.Unused, DataTabKeys.Reports],
            AweDataTabPolicy.VisibleFor(archive: false, hasUnused: true));
        Assert.Equal(
            [DataTabKeys.Overview, DataTabKeys.Records, DataTabKeys.Dialogue, DataTabKeys.Actors, DataTabKeys.Unused, DataTabKeys.Reports],
            AweDataTabPolicy.VisibleFor(archive: false, hasDialogue: true, hasActors: true, hasUnused: true));
    }

    [Fact]
    public void ArchiveDataOffersOverviewAndRecordsAndNeverActorsOrReports()
    {
        Assert.Equal([DataTabKeys.Overview, DataTabKeys.Records], AweDataTabPolicy.VisibleFor(archive: true));
        Assert.Equal([DataTabKeys.Overview, DataTabKeys.Records, DataTabKeys.Unused],
            AweDataTabPolicy.VisibleFor(archive: true, hasUnused: true));
        Assert.Equal([DataTabKeys.Overview, DataTabKeys.Records, DataTabKeys.Dialogue, DataTabKeys.Unused],
            AweDataTabPolicy.VisibleFor(archive: true, hasDialogue: true, hasActors: true, hasUnused: true));
    }

    [Theory]
    [InlineData(ArchiveSourceKind.Omt, true)]
    [InlineData(ArchiveSourceKind.InstallShield, false)]
    [InlineData(ArchiveSourceKind.DiscImage, false)]
    public void OnlyAnOmtArchiveMayHoldUnusedContent(ArchiveSourceKind kind, bool expected)
    {
        Assert.Equal(expected, AweDataTabPolicy.MayHoldUnusedContent(kind));
    }

    [Fact]
    public void AFolderMayHoldUnusedContentOnceAnOmtFileSitsAnywhereBelowIt()
    {
        var token = TestContext.Current.CancellationToken;
        var source = Directory.CreateTempSubdirectory("awe-unused-");
        try
        {
            File.WriteAllText(Path.Combine(source.FullName, "level1.omt.bak"), "another extension");
            Assert.False(AweDataTabPolicy.MayHoldUnusedContent(source.FullName, token));
            Assert.False(AweDataTabPolicy.MayHoldUnusedContent(Path.Combine(source.FullName, "missing"), token));

            var nested = Directory.CreateDirectory(Path.Combine(source.FullName, "data", "levels"));
            File.WriteAllText(Path.Combine(nested.FullName, "level1.omt"), "the name alone decides");
            Assert.True(AweDataTabPolicy.MayHoldUnusedContent(source.FullName, token));
        }
        finally
        {
            source.Delete(recursive: true);
        }
    }

    [Fact]
    public void ACanceledUnusedContentCheckWalksNothing()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            AweDataTabPolicy.MayHoldUnusedContent(Path.GetTempPath(), cancellation.Token));
    }

    [Fact]
    public void TheOverviewSeparatesExaminedFilesFromDecodedRows()
    {
        var source = Directory.CreateTempSubdirectory("awe-overview-");
        var badLevel = Path.Combine(source.FullName, "level1.gam");
        var badTable = Path.Combine(source.FullName, "bad.sb2");
        try
        {
            File.WriteAllText(badLevel, "broken level");
            File.WriteAllText(badTable, "unsupported table");
            var catalog = ScriptBrowserCatalog.Scan(source.FullName, TestContext.Current.CancellationToken);
            var cards = SourceOverviewPresentation.Groups(catalog);

            Assert.Equal(2, catalog.FilesExamined);
            Assert.Empty(catalog.Catalog.Levels);
            Assert.Empty(catalog.Tables);
            Assert.All(cards.Take(3).SelectMany(card => card.Counts), count => Assert.Equal(0, count.Count));
            Assert.True(cards[3].SpansColumns);
            Assert.Equal(1, cards[3].Counts[0].Count);
        }
        finally
        {
            File.Delete(badLevel);
            File.Delete(badTable);
            source.Delete();
        }
    }
}
