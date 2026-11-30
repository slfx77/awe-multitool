using System.Globalization;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Presentation.Scripts;

namespace AweMultitool.Tests.Core.Presentation.Scripts;

/// <summary>Checks native script-table cells against original parsed identities, text and numeric metadata.</summary>
public sealed class ScriptItemTableProjectionTests
{
    /// <summary>Uses the domain's first tag and retains exact class facts without changing duplicate source properties.</summary>
    [Fact]
    public void EntityCellsPreserveDomainTagClassAndSourceOrdinal()
    {
        var first = Text("ObjectTag", " café 入口 ");
        var duplicate = Text("ObjectTag", "replacement must not win");
        GamProperty[] properties = [first, duplicate];
        var entity = new GamObject("ZZZ1", properties, 0xF1234567, checksumValid: false);

        var row = ScriptItemTableProjection.ForEntity(12345, entity, "C3DCafé");

        Assert.Equal(ScriptItemTableKind.Entity, row.Kind);
        Assert.Equal(12345, row.SourceIndex);
        Assert.Equal(" café 入口 ", row.Name);
        Assert.Equal("ZZZ1", row.Value);
        Assert.Equal("C3DCafé", row.Detail);
        Assert.Null(row.NumericValue);
        Assert.Null(row.NumericDetail);
        Assert.Same(properties, entity.Properties);
        Assert.Same(first, entity.Properties[0]);
        Assert.Same(duplicate, entity.Properties[1]);
        Assert.Equal("replacement must not win", duplicate.Text);
        Assert.Equal(0xF1234567u, entity.Checksum);
        Assert.False(entity.IsChecksumValid);
    }

    /// <summary>Leaves empty tags and unresolved classes empty while preserving the domain's missing-tag fallback.</summary>
    [Fact]
    public void EmptyAndMissingEntityTagsRemainDistinct()
    {
        var empty = new GamObject("ZZZ1", [Text("ObjectTag", "")], 0, checksumValid: true);
        var missing = new GamObject("ZZZ1", [], 0, checksumValid: true);
        var emptyRow = ScriptItemTableProjection.ForEntity(2, empty, null);
        var missingRow = ScriptItemTableProjection.ForEntity(10, missing, null);

        Assert.Empty(emptyRow.Name);
        Assert.Empty(emptyRow.Detail);
        Assert.Equal("ZZZ1", missingRow.Name);
        Assert.Empty(missingRow.Detail);
        Assert.Equal([2, 10], new[] { missingRow, emptyRow }.OrderBy(row => row.SourceIndex).Select(row => row.SourceIndex));
        Assert.Same(empty.Properties[0], empty.Get("ObjectTag"));
        Assert.Empty(missing.Properties);
    }

    /// <summary>Preserves decoded text and declared encoded lengths independently, including duplicate and empty rows.</summary>
    [Fact]
    public void TableLinesKeepNumericMetadataAndOriginalFields()
    {
        string[] fields = ["café", "入口", ""];
        var line = new ScriptLine
        {
            Index = 10002,
            Text = "café\t入口\t",
            Fields = fields,
            ByteCount = 1234,
            EndsWithNewLine = true
        };
        var duplicate = new ScriptLine
        {
            Index = 10003,
            Text = line.Text,
            Fields = fields,
            ByteCount = 10,
            EndsWithNewLine = false
        };
        var empty = new ScriptLine
        {
            Index = 2,
            Text = "",
            Fields = [""],
            ByteCount = 0,
            EndsWithNewLine = false
        };
        ScriptLine[] source = [line, duplicate, empty];
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var rows = source.Select(ScriptItemTableProjection.ForLine).ToArray();

            Assert.All(rows, row => Assert.Equal(ScriptItemTableKind.TableLine, row.Kind));
            Assert.Equal([10002, 10003, 2], rows.Select(row => row.SourceIndex));
            Assert.Equal(["café\t入口\t", "café\t入口\t", ""], rows.Select(row => row.Name));
            Assert.Equal(["1234", "10", "0"], rows.Select(row => row.Value));
            Assert.Equal(["3", "3", "1"], rows.Select(row => row.Detail));
            Assert.Equal([1234, 10, 0], rows.Select(row => row.NumericValue));
            Assert.Equal([3, 3, 1], rows.Select(row => row.NumericDetail));
            Assert.Equal([2, 10003, 10002], rows.OrderBy(row => row.NumericValue).Select(row => row.SourceIndex));
            Assert.NotSame(rows[0], rows[1]);
            Assert.Same(line, source[0]);
            Assert.Same(duplicate, source[1]);
            Assert.Same(empty, source[2]);
            Assert.Same(fields, line.Fields);
            Assert.Same(fields, duplicate.Fields);
            Assert.Equal(["café", "入口", ""], fields);
            Assert.True(line.EndsWithNewLine);
            Assert.False(duplicate.EndsWithNewLine);
            Assert.Equal(1234, line.ByteCount);
        }
        finally { CultureInfo.CurrentCulture = previousCulture; }
    }

    /// <summary>Retains each definition assignment while showing the parser's separate case-insensitive last-wins result.</summary>
    [Fact]
    public void DefinitionRowsDistinguishAuthoredAndResolvedValues()
    {
        var definition = DefFile.ParseText("Caption=first\ncaption=café €\nEmpty=\n=unnamed\n", "source.def");
        var originalEntries = definition.Entries.ToArray();
        var originalResolved = definition.Resolved.ToArray();
        var rows = definition.Entries.Select((entry, index) =>
            ScriptItemTableProjection.ForDefinition(index, entry.Key, entry.Value, definition.Value(entry.Key)!)).ToArray();

        Assert.All(rows, row =>
        {
            Assert.Equal(ScriptItemTableKind.Definition, row.Kind);
            Assert.Null(row.NumericValue);
            Assert.Null(row.NumericDetail);
        });
        Assert.Equal([0, 1, 2, 3], rows.Select(row => row.SourceIndex));
        Assert.Equal(["Caption", "caption", "Empty", ""], rows.Select(row => row.Name));
        Assert.Equal(["first", "café €", "", "unnamed"], rows.Select(row => row.Value));
        Assert.Equal(["café €", "café €", "", "unnamed"], rows.Select(row => row.Detail));
        Assert.NotSame(rows[0], rows[1]);
        for (var index = 0; index < originalEntries.Length; index++) Assert.Same(originalEntries[index], definition.Entries[index]);
        Assert.Equal(originalResolved, definition.Resolved.ToArray());
        Assert.Equal("first", definition.Entries[0].Value);
        Assert.Equal("café €", definition.Value("CAPTION"));

        var exact = ScriptItemTableProjection.ForDefinition(99, " key ", " raw\tvalue ", " resolved ");
        Assert.Equal(" key ", exact.Name);
        Assert.Equal(" raw\tvalue ", exact.Value);
        Assert.Equal(" resolved ", exact.Detail);
    }

    /// <summary>Preserves parser-produced raw lines and verbs without treating row classification as whole-file recognition.</summary>
    [Fact]
    public void ScriptRowsKeepParsedOrdinalsRawTextAndClassification()
    {
        var script = Gen4ScriptFile.ParseText(
            "\n  *départ\r\n\r\nPrInT café €\r\nunknown_command 入口\nPrInT café €\n", "source.txt");
        var originalLines = script.Lines.ToArray();
        var originalTokens = script.Lines.Select(line => line.Tokens.ToArray()).ToArray();
        var rows = script.Lines.Select((line, index) => ScriptItemTableProjection.ForScript(index, line)).ToArray();

        Assert.False(script.IsRecognizedScript);
        Assert.All(rows, row =>
        {
            Assert.Equal(ScriptItemTableKind.Script, row.Kind);
            Assert.Null(row.NumericValue);
            Assert.Null(row.NumericDetail);
        });
        Assert.Equal([0, 1, 2, 3], rows.Select(row => row.SourceIndex));
        Assert.Equal(["  *départ", "PrInT café €", "unknown_command 入口", "PrInT café €"], rows.Select(row => row.Name));
        Assert.Equal(["", "PrInT", "unknown_command", "PrInT"], rows.Select(row => row.Value));
        Assert.Equal(["label", "command", "command", "command"], rows.Select(row => row.Detail));
        Assert.NotSame(rows[1], rows[3]);
        for (var index = 0; index < originalLines.Length; index++)
        {
            Assert.Same(originalLines[index], script.Lines[index]);
            Assert.Equal(originalTokens[index], script.Lines[index].Tokens);
        }
    }

    /// <summary>Uses explicit parsed classification flags and keeps an empty raw line free from display placeholders.</summary>
    [Fact]
    public void ScriptProjectionHonorsLabelPrecedenceAndNullVerbText()
    {
        string[] tokens = ["retained", "tokens"];
        var label = new Gen4ScriptLine(" *label ", "reported", tokens, IsLabel: true);
        var text = new Gen4ScriptLine("", null, tokens, IsLabel: false);
        var labelRow = ScriptItemTableProjection.ForScript(10, label);
        var textRow = ScriptItemTableProjection.ForScript(11, text);

        Assert.Equal(" *label ", labelRow.Name);
        Assert.Equal("reported", labelRow.Value);
        Assert.Equal("label", labelRow.Detail);
        Assert.Empty(textRow.Name);
        Assert.Empty(textRow.Value);
        Assert.Equal("text", textRow.Detail);
        Assert.Equal(11, textRow.SourceIndex);
        Assert.Same(tokens, label.Tokens);
        Assert.Same(tokens, text.Tokens);
        Assert.Equal(["retained", "tokens"], tokens);
    }

    /// <summary>Creates a parsed text property without coupling projection checks to binary encoding.</summary>
    /// <param name="name">Exact original property name.</param><param name="value">Exact decoded property text.</param>
    /// <returns>A caller-owned domain property with no stream or preview lifetime.</returns>
    private static GamProperty Text(string name, string value) =>
        new() { Name = name, Kind = GamValueKind.Text, Text = value, Raw = [] };
}
