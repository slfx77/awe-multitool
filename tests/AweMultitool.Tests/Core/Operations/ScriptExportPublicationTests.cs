using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks that staged script publication preserves destinations and established output bytes.</summary>
public sealed class ScriptExportPublicationTests : IDisposable
{
    private static readonly string[] ExpectedPropertyNames =
        ["ObjectTag", "Index", "objecttag", "Code", "Flags", "Unset", "Positive", "Negative"];
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"AweMultitool.ScriptPublication.{Guid.NewGuid():N}");

    /// <summary>Creates an isolated output directory for real filesystem publication checks.</summary>
    public ScriptExportPublicationTests() => Directory.CreateDirectory(_root);

    /// <summary>Cancellation admitted before either entry point preserves existing bytes and creates no new output tree.</summary>
    /// <param name="asynchronous">Whether to use the GUI's asynchronous entry point or the synchronous CLI entry point.</param>
    /// <returns>Completion after both replacement and first-publication destinations remain untouched.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreCancellationLeavesDestinationsUntouched(bool asynchronous)
    {
        var token = TestContext.Current.CancellationToken;
        var existing = Path.Combine(_root, "existing.tsv");
        byte[] original = [0xef, 0xbb, 0xbf, 0x00, 0xff, 0x0a];
        await File.WriteAllBytesAsync(existing, original, token);
        var missingDirectory = Path.Combine(_root, "missing");
        var missing = Path.Combine(missingDirectory, "new.tsv");
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();

        foreach (var destination in new[] { existing, missing })
        {
            var request = new ScriptExportRequest("replacement", destination);
            if (asynchronous)
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    new ScriptExportOperation().ExecuteAsync(request, canceled.Token));
            }
            else
            {
                Assert.ThrowsAny<OperationCanceledException>(() => ScriptExportOperation.Execute(request, canceled.Token));
            }
        }

        Assert.Equal(original, await File.ReadAllBytesAsync(existing, token));
        Assert.False(Directory.Exists(missingDirectory));
        Assert.Equal(existing, Assert.Single(Directory.GetFiles(_root, "*", SearchOption.AllDirectories)));
    }

    /// <summary>A captured GAM that fails after its first object cannot publish a partial document or strand staging files.</summary>
    /// <param name="existingDestination">Whether publication would replace a previously successful output.</param>
    /// <returns>Completion after the serializer failure leaves only the original destination, when present.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MalformedCapturedGamDoesNotPublishPartialJson(bool existingDestination)
    {
        var token = TestContext.Current.CancellationToken;
        var destination = Path.Combine(_root, "level.json");
        var original = Encoding.UTF8.GetBytes("{\"previous\":\"café\"}\n");
        if (existingDestination) await File.WriteAllBytesAsync(destination, original, token);
        var level = new GamLevel
        {
            LevelId = "LEV1",
            Objects = [new GamObject("3TRE", [TextProperty("ObjectTag", new string('x', 32_768))], 0, true), null!]
        };

        await Assert.ThrowsAsync<NullReferenceException>(() =>
            new ScriptExportOperation().ExecuteAsync(new ScriptExportRequest(level, destination), token));

        var files = Directory.GetFiles(_root, "*", SearchOption.AllDirectories);
        if (existingDestination)
        {
            Assert.Equal(destination, Assert.Single(files));
            Assert.Equal(original, await File.ReadAllBytesAsync(destination, token));
        }
        else
        {
            Assert.Empty(files);
        }
    }

    /// <summary>Streaming GAM output retains duplicate-key replacement, first-key order, tag lookup, escaping and named floats.</summary>
    /// <returns>Completion after both operation entry points match the established JSON tree serializer byte for byte.</returns>
    [Fact]
    public async Task GamPublicationMatchesEstablishedJsonSemantics()
    {
        var token = TestContext.Current.CancellationToken;
        var level = new GamLevel
        {
            LevelId = "LEVé",
            Objects = [new GamObject("3TRE", [
                TextProperty("ObjectTag", "first tag"),
                new GamProperty { Name = "Index", Kind = GamValueKind.Word, Raw = [0, 0, 0, 7] },
                TextProperty("ObjectTag", "last café\r\n\t☃"),
                TextProperty("objecttag", "different JSON key"),
                new GamProperty { Name = "Code", Kind = GamValueKind.Enumeration, Raw = [0x33, 0x54, 0x52, 0x45] },
                new GamProperty { Name = "Flags", Kind = GamValueKind.Flags, Raw = [0, 0xaa, 0xff, 1] },
                new GamProperty { Name = "Unset", Kind = GamValueKind.Real, Raw = [0x7f, 0xc0, 0, 0] },
                new GamProperty { Name = "Positive", Kind = GamValueKind.Real, Raw = [0x7f, 0x80, 0, 0] },
                new GamProperty { Name = "Negative", Kind = GamValueKind.Real, Raw = [0xff, 0x80, 0, 0] }
            ], 0, true)]
        };
        var established = GamJsonWriter.ToJson(level).ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
        });
        var expected = Encoding.UTF8.GetBytes(established);
        var synchronous = Path.Combine(_root, "sync.json");
        var asynchronous = Path.Combine(_root, "async.json");

        Assert.True(ScriptExportOperation.Execute(new ScriptExportRequest(level, synchronous), token));
        Assert.True(await new ScriptExportOperation().ExecuteAsync(new ScriptExportRequest(level, asynchronous), token));

        Assert.Equal(expected, await File.ReadAllBytesAsync(synchronous, token));
        Assert.Equal(expected, await File.ReadAllBytesAsync(asynchronous, token));
        Assert.Equal((byte)'{', expected[0]);
        Assert.Equal((byte)'}', expected[^1]);
        using var document = JsonDocument.Parse(expected);
        var entity = document.RootElement.GetProperty("objects")[0];
        Assert.Equal("first tag", entity.GetProperty("tag").GetString());
        var properties = entity.GetProperty("properties");
        Assert.Equal(ExpectedPropertyNames,
            properties.EnumerateObject().Select(property => property.Name));
        Assert.Equal("last café\r\n\t☃", properties.GetProperty("ObjectTag").GetString());
        Assert.Equal("different JSON key", properties.GetProperty("objecttag").GetString());
        Assert.Equal("'3TRE'", properties.GetProperty("Code").GetString());
        Assert.Equal("0x00AAFF01", properties.GetProperty("Flags").GetString());
        Assert.Equal("NaN", properties.GetProperty("Unset").GetString());
        Assert.Equal("Infinity", properties.GetProperty("Positive").GetString());
        Assert.Equal("-Infinity", properties.GetProperty("Negative").GetString());
    }

    /// <summary>Bounded text writes retain supplementary characters, authored line endings and the absence of a UTF-8 BOM.</summary>
    /// <returns>Completion after captured text and table exports match their original UTF-8 representation.</returns>
    [Fact]
    public async Task LongUnicodeTextAndTableLinesKeepExactBytes()
    {
        var token = TestContext.Current.CancellationToken;
        var text = new string('a', 65_535) + "😀 café\r\nnext\tline\n";
        var textDestination = Path.Combine(_root, "text.tsv");
        var tableDestination = Path.Combine(_root, "table.txt");
        var table = new ScriptTable
        {
            Name = "dialogue.sbt",
            Kind = ScriptTableKind.Dialogue,
            BytesConsumed = 0,
            Lines = [Line(0, ""), Line(1, text), Line(2, "last ☃"), Line(3, "")]
        };

        Assert.True(ScriptExportOperation.Execute(new ScriptExportRequest(text, textDestination), token));
        Assert.True(await new ScriptExportOperation().ExecuteAsync(new ScriptExportRequest(table, tableDestination), token));

        Assert.Equal(Encoding.UTF8.GetBytes(text), await File.ReadAllBytesAsync(textDestination, token));
        Assert.Equal(Encoding.UTF8.GetBytes("\n" + text + "\nlast ☃\n"),
            await File.ReadAllBytesAsync(tableDestination, token));
        Assert.Equal(2, Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Creates a text property without changing the GAM object's independent tag lookup behavior.</summary>
    /// <param name="name">The exact, case-sensitive JSON property name.</param>
    /// <param name="value">The decoded text to retain verbatim.</param>
    /// <returns>A captured text property for the production serializer.</returns>
    private static GamProperty TextProperty(string name, string value) =>
        new() { Name = name, Kind = GamValueKind.Text, Raw = [], Text = value };

    /// <summary>Creates a captured table line with independently retained text and tab fields.</summary>
    /// <param name="index">The source row identity.</param>
    /// <param name="text">The source text, including any retained embedded terminators.</param>
    /// <returns>A complete line for the table serializer.</returns>
    private static ScriptLine Line(int index, string text) => new()
    {
        Index = index,
        Text = text,
        Fields = text.Split('\t'),
        ByteCount = 0,
        EndsWithNewLine = false
    };

    /// <summary>Removes only this test instance's temporary output directory after all writes have settled.</summary>
    public void Dispose() => Directory.Delete(_root, recursive: true);
}
