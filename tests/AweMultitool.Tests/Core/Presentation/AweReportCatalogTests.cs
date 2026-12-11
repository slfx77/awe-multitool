using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Presentation.Reports;
using Slfx77.Multitool.Core.Presentation.Reports;

namespace AweMultitool.Tests.Core.Presentation;

public sealed class AweReportCatalogTests
{
    [Fact]
    public async Task TextAndMergedPreviewsMatchTheEstablishedExports()
    {
        var root = Directory.CreateTempSubdirectory("awe-reports-");
        var textPath = Path.Combine(root.FullName, "former.txt");
        var tsvPath = Path.Combine(root.FullName, "former.tsv");
        var token = TestContext.Current.CancellationToken;
        try
        {
            const string text = "Noël\tOriginal words 🌎";
            var table = new ScriptTable
            {
                Name = "scene.sbt",
                Kind = ScriptTableKind.Dialogue,
                BytesConsumed = 0,
                Lines = [new ScriptLine
                {
                    Index = 3, Text = text, Fields = text.Split('\t'), ByteCount = text.Length, EndsWithNewLine = false
                }]
            };
            var tablePath = Path.Combine(root.FullName, table.Name);
            var catalog = new ScriptBrowserCatalogResult(GamScriptCatalog.Load(root.FullName, token),
                [new ScriptTableSource(tablePath, table, "original-digest")]);
            var reports = AweReportCatalog.Build(root.FullName, catalog);

            Assert.True(ScriptExportOperation.Execute(new ScriptExportRequest(table, textPath), token));
            await ScriptTableExport.WriteTsvAsync(tsvPath, [(table, table.Name)], token);
            Assert.Equal(await File.ReadAllBytesAsync(textPath, token),
                WrittenBytes(Assert.Single(reports, report => report.Entry.Key == table.Name).Entry, token));
            var merged = await File.ReadAllBytesAsync(tsvPath, token);
            Assert.Equal(merged, WrittenBytes(Assert.Single(reports, report => report.Entry.FileName == "scripts.tsv").Entry, token));
            Assert.Equal(merged, WrittenBytes(Assert.Single(reports, report => report.Entry.FileName == "dialogue.tsv").Entry, token));
        }
        finally
        {
            File.Delete(textPath);
            File.Delete(tsvPath);
            root.Delete();
        }
    }

    [Fact]
    public void PlainDialogueAppearsInReportsAndExportsUnderADistinctName()
    {
        var root = Path.Combine(Path.GetTempPath(), "awe-plain-dialogue");
        var sourcePath = Path.Combine(root, "Dialogue", "dialogue.txt");
        var token = TestContext.Current.CancellationToken;
        using var input = new MemoryStream("Scene\tConver.\tSpeaker\tLine\nlevel1\ta\tplayer\tRecorded line\n"u8.ToArray());
        var dialogue = PlainDialogueTable.TryRead(input, "dialogue.txt", token);
        Assert.NotNull(dialogue);
        var catalog = new ScriptBrowserCatalogResult(GamScriptCatalog.Empty, [])
        {
            PlainTextDialogue = [new ScriptTableSource(sourcePath, dialogue.Table, dialogue.Sha256)]
        };

        var reports = AweReportCatalog.Build(root, catalog);
        var source = Assert.Single(reports, report => report.Entry.Key == Path.GetRelativePath(root, sourcePath));
        Assert.Equal("dialogue.report.txt", source.Entry.FileName);
        var combined = Assert.Single(reports, report => report.Entry.FileName == "dialogue.tsv");
        Assert.Contains("Recorded line", System.Text.Encoding.UTF8.GetString(WrittenBytes(combined.Entry, token)));
        Assert.DoesNotContain(reports, report => report.Entry.FileName == "scripts.tsv");
    }

    private static byte[] WrittenBytes(ReportEntry report, CancellationToken token)
    {
        using var output = new MemoryStream();
        ReportContent.WriteUtf8(report, output, token);
        return output.ToArray();
    }
}
