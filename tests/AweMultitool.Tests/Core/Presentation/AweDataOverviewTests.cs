using AweMultitool.Core.Browsing;
using AweMultitool.Core.Presentation.Data;
using Slfx77.Multitool.Core.Presentation.DataTabs;

namespace AweMultitool.Tests.Core.Presentation;

public sealed class AweDataOverviewTests
{
    [Fact]
    public void FolderDataOffersOverviewThenRecordsAndArchivesKeepTheirRoute()
    {
        Assert.Equal([DataTabKeys.Overview, DataTabKeys.Records, DataTabKeys.Reports],
            AweDataTabPolicy.VisibleFor(archive: false));
        Assert.Equal([DataTabKeys.Overview, DataTabKeys.Records, DataTabKeys.Dialogue, DataTabKeys.Reports],
            AweDataTabPolicy.VisibleFor(archive: false, hasDialogue: true));
        Assert.Empty(AweDataTabPolicy.VisibleFor(archive: true));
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
