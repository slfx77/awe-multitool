using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Presentation.Dialogue;
using Slfx77.Multitool.Core.Dialogue;

namespace AweMultitool.Tests.Core.Presentation;

public sealed class AweDialogueCatalogTests
{
    [Theory]
    [InlineData("Thread\tNest\tSpeaker\tLine\tRepeat\tCondition\tPrevent\tPovent\tStage Directions")]
    [InlineData("Thread\tNest\tSpeaker\tLine\tRepeat\tCondition\tPrevent\tPovent\tStage Direction")]
    [InlineData("Thread\tNest\tSpeaker\tLine\tRepeat\tCondition\tPrevent\tStage Directions")]
    [InlineData("Thread\tNest\tSpeaker\tLine\tRepeat\tCondition\tPrevent\tPovent\tStage Directions\tExtra1\tExtra2")]
    public void ProjectsRaggedRowsWithAllNamedFieldsAndOriginalVoiceIndex(string columns)
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "dialogue-fixture"));
        var table = new ScriptTableSource(Path.Combine(root, "Dialogue", "level1.sbt"), new ScriptTable
        {
            Kind = ScriptTableKind.Dialogue,
            Name = "level1.sbt",
            BytesConsumed = 0,
            Lines =
            [
                Line(0, "Scene\tConver.\t" + columns),
                Line(2, "level1\ta\tb\tc\tsb\t\"Original words.\"\t\tflag"),
                Line(5, "level1\ta")
            ]
        }, "original-digest");

        var catalog = AweDialogueCatalog.Build(root, "Game", [table], new("Table", "Scene", "Speaker", "Fields", "Unnamed"),
            TestContext.Current.CancellationToken);
        var document = catalog.Document;
        var scene = Assert.Single(Assert.Single(document.Anchors).Children);
        var topic = Assert.Single(document.Topics);
        Assert.Equal("level1", scene.Name);
        Assert.Equal("a", topic.Name);
        Assert.Equal(topic.Key, Assert.Single(scene.Topics));
        Assert.Equal("sb", Assert.Single(document.Speakers).Code);
        Assert.Collection(topic.Lines, first =>
        {
            Assert.Equal("2", first.NumberText);
            Assert.Equal("\"Original words.\"", Assert.Single(first.Parts).Text);
            Assert.Equal("Condition: flag", Assert.Single(first.Conditions).Text);
            Assert.Empty(first.Links);
            var source = Assert.IsType<AweDialogueLineSource>(catalog.FindSource(first.Key));
            Assert.Same(table, source.Table);
            Assert.Equal(2, source.Index);
            Assert.True(source.SupportsVoice);
        }, ragged =>
        {
            Assert.Equal("5", ragged.NumberText);
            Assert.Null(ragged.Speaker);
            var fields = Assert.Single(ragged.Sections).Fields;
            Assert.Equal("Scene\tConver.\t" + columns, string.Join('\t', fields.Select(field => field.Name)));
            Assert.All(fields.Skip(2), field => Assert.Empty(field.Value));
        });
        _ = ConversationIndex.Create(document);
    }

    [Fact]
    public void ProjectsTheFirstHeaderlessRowWithItsSpeakerAndListener()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "dialogue-fixture"));
        var source = new ScriptTableSource(Path.Combine(root, "Text", "c1l2s1.sb2"), new ScriptTable
        {
            Kind = ScriptTableKind.Script,
            Name = "c1l2s1.sb2",
            BytesConsumed = 0,
            Lines = [Line(0, "121\tA\tA\tA\tSB\tfish\tExample line\t0\t0\t0\t0")]
        }, "digest");
        var catalog = AweDialogueCatalog.Build(root, "Game", [source], new("Table", "Scene", "Speaker", "Fields", "Unnamed"),
            TestContext.Current.CancellationToken);
        var line = Assert.Single(Assert.Single(catalog.Document.Topics).Lines);
        Assert.Equal("0", line.NumberText);
        Assert.Equal("Example line", Assert.Single(line.Parts).Text);
        Assert.Equal("SB", Assert.Single(catalog.Document.Speakers).Code);
        Assert.Contains(Assert.Single(line.Sections).Fields, field => field is { Name: "Listener", Value: "fish" });
        Assert.False(catalog.FindSource(line.Key)!.SupportsVoice);
    }

    [Fact]
    public void ReadsNamedPlainTextColumnsAndPreservesTheOriginalRowAndBytes()
    {
        using var stream = new MemoryStream(
            "Scene\tConver.\tSpeaker\tLine\r\nlevel1\t1\tdragster\tExample line\r\n"u8.ToArray());
        var result = PlainDialogueTable.TryRead(stream, "dialogue.txt", TestContext.Current.CancellationToken);
        Assert.NotNull(result);
        Assert.Equal(stream.Length, result.Table.BytesConsumed);
        Assert.Equal(64, result.Sha256.Length);
        Assert.Equal(2, result.Table.Lines.Count);
        var line = result.Table.Lines[1];
        Assert.Equal(1, line.Index);
        Assert.Equal("Example line", line.Fields[3]);
        Assert.True(line.EndsWithNewLine);
    }

    private static ScriptLine Line(int index, string text) => new()
    {
        Index = index,
        Text = text,
        Fields = text.Split('\t'),
        ByteCount = text.Length,
        EndsWithNewLine = true
    };
}
