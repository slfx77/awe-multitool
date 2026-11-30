using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Script;

namespace AweMultitool.Tests.Core.Formats.Script;

/// <summary>Checks header-only audio resolution against the existing conversation parser and original source-row ownership.</summary>
public sealed class DialogueAudioHeaderTests
{
    private const string Header = "Scene\tConver.\tThread\tNest\tSpeaker\tLine";

    /// <summary>Physical header boundaries and column aliases retain original row identities, ragged fields and literal text.</summary>
    /// <param name="header">An authored header with legacy CR, embedded LF, alias or duplicate-column behavior.</param>
    [Theory]
    [InlineData(Header + "\r\r")]
    [InlineData("Scene\tConver.\t THREAD \tNest\t Speakers \t Lines \r\r\nignored\tcolumns")]
    [InlineData(Header + "\tLine")]
    public void HeaderLookupPreservesLegacyColumnsAndOriginalRows(string header)
    {
        var root = Path.Combine(Path.GetTempPath(), "AweDialogueHeader");
        var path = Path.Combine(root, "Dialogue", "scene.sbt");
        var original = Line(7, "scene\ta\tb\tc\t\"Speaker\"\tfirst\nsecond\r");
        var table = Table(
        [
            // The original parser reads header Text, not this independently retained field projection.
            Line(0, header, ["unused"]), original, Line(11, ""), Line(19, "scene\ta")
        ]);
        var candidate = new DialogueAudioCandidate(new AudioRef
        {
            Origin = AudioOrigin.LooseFile,
            SourcePath = Path.Combine(root, "VO", "scene", "sceneabc.sbv"),
            RelativePath = "VO/scene/sceneabc.sbv",
            Name = "sceneabc",
            Length = 44
        }, "original-wave-hash");
        var token = TestContext.Current.CancellationToken;
        var legacy = DialogueTable.FromScript(table);
        var columns = DialogueTable.ReadColumns(table, token);
        Assert.Equal(legacy.Columns, columns);
        Assert.Equal(legacy.IndexOf("Speaker"), DialogueTable.IndexOf(columns, "Speaker"));
        Assert.Equal(legacy.IndexOf("Line"), DialogueTable.IndexOf(columns, "Line"));

        var report = DialogueAudioResolver.Resolve(root, path, "original-table-hash", table, [candidate], token);

        Assert.Equal(DialogueAudioResolver.Profile, report.Profile);
        Assert.Equal("Dialogue/scene.sbt", report.TablePath);
        Assert.Equal("original-table-hash", report.TableSha256);
        Assert.Equal(3, report.Rows.Count);
        var resolved = report.Rows[0];
        Assert.Equal(7, resolved.LineIndex);
        Assert.Equal("Dialogue/scene.sbt#line=7", resolved.Id);
        Assert.Equal(("scene", "a", "b", "c"),
            (resolved.Scene, resolved.Conversation, resolved.Thread, resolved.Nest));
        Assert.Equal("\"Speaker\"", resolved.Speaker);
        Assert.Equal("first\nsecond\r", resolved.Text);
        Assert.Same(original.Fields[5], resolved.Text);
        Assert.Equal("VO/scene/sceneabc.sbv", resolved.ExpectedPath);
        Assert.Equal(DialogueAudioStatus.Matched, resolved.Status);
        Assert.Same(candidate, Assert.Single(resolved.Candidates));
        Assert.Equal("Exact scene-relative identity from the LCP PC corpus layout.", resolved.Reason);
        Assert.Equal(11, report.Rows[1].LineIndex);
        Assert.Equal("Dialogue/scene.sbt#line=11", report.Rows[1].Id);
        Assert.Equal("", report.Rows[1].Scene);
        Assert.Equal(DialogueAudioStatus.Unsupported, report.Rows[1].Status);
        var ragged = report.Rows[2];
        Assert.Equal(19, ragged.LineIndex);
        Assert.Equal(("scene", "a", "", "", "", ""),
            (ragged.Scene, ragged.Conversation, ragged.Thread, ragged.Nest, ragged.Speaker, ragged.Text));
        Assert.Equal(DialogueAudioStatus.Unsupported, ragged.Status);
        Assert.Null(ragged.ExpectedPath);
    }

    /// <summary>Forced dialogue classifications still reject precisely the headers rejected by the full parser.</summary>
    /// <param name="header">The malformed first line, or null for an empty table.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("scene\tConver.\tThread")]
    [InlineData("\nScene\tConver.")]
    public void MalformedHeaderRetainsOriginalFailure(string? header)
    {
        var table = Table(header is null ? [] : [Line(0, header)]);
        var root = Path.Combine(Path.GetTempPath(), "AweDialogueHeader");
        var expected = Assert.Throws<InvalidDataException>(() => DialogueTable.FromScript(table));

        var actual = Assert.Throws<InvalidDataException>(() => DialogueAudioResolver.Resolve(root,
            Path.Combine(root, "Dialogue", "scene.sbt"), "unchanged", table, [], TestContext.Current.CancellationToken));

        Assert.Equal(expected.Message, actual.Message);
    }

    /// <summary>The existing canceled resolver lifetime prevents malformed-header work and preserves its original token.</summary>
    [Fact]
    public void CanceledHeaderProjectionCannotReturnColumns()
    {
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        canceled.Cancel();
        var table = Table([Line(0, "malformed")]);

        var error = Assert.Throws<OperationCanceledException>(() => DialogueTable.ReadColumns(table, canceled.Token));

        Assert.Equal(canceled.Token, error.CancellationToken);
    }

    /// <summary>Resolving a large decoded table retains its original text instead of allocating a complete joined representation.</summary>
    [Fact]
    public void ResolutionAllocationStaysBelowDecodedTextSize()
    {
        const int rowCount = 1024;
        var root = Path.Combine(Path.GetTempPath(), "AweDialogueHeader");
        var path = Path.Combine(root, "Dialogue", "scene.sbt");
        var token = TestContext.Current.CancellationToken;
        var text = "scene\ta\tb\tc\tspeaker\t" + new string('x', 4000);
        var first = Line(1, text);
        _ = DialogueAudioResolver.Resolve(root, path, "warmup", Table([Line(0, Header), first]), [], token);
        var lines = new ScriptLine[rowCount + 1];
        lines[0] = Line(0, Header);
        for (var index = 1; index < lines.Length; index++) lines[index] = Line(index, text, first.Fields);
        var table = Table(lines);
        var originalTextBytes = (long)rowCount * text.Length * sizeof(char);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var report = DialogueAudioResolver.Resolve(root, path, "original-table-hash", table, [], token);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Dialogue header resolution: rows={rowCount}, decodedTextBytes={originalTextBytes}, allocatedBytes={allocated}.");
        Assert.Equal(rowCount, report.Rows.Count);
        Assert.Equal("original-table-hash", report.TableSha256);
        Assert.Equal("Dialogue/scene.sbt#line=1024", report.Rows[^1].Id);
        Assert.All(report.Rows, row =>
        {
            Assert.Same(first.Fields[5], row.Text);
            Assert.Equal("VO/scene/sceneabc.sbv", row.ExpectedPath);
            Assert.Equal(DialogueAudioStatus.Ambiguous, row.Status);
            Assert.Equal("Multiple source rows declare the same scene/conversation/thread/nest identity.", row.Reason);
            Assert.Empty(row.Candidates);
        });
        Assert.True(allocated < originalTextBytes / 2,
            $"Resolution allocated {allocated} bytes for {originalTextBytes} bytes of decoded text.");
    }

    /// <summary>Retains independently authored decoded rows under the same dialogue classification used by source parsing.</summary>
    /// <param name="lines">Original rows whose text, fields and authored indices must not be replaced.</param>
    /// <returns>A decoded source table requiring no fixture files or sample payloads.</returns>
    private static ScriptTable Table(IReadOnlyList<ScriptLine> lines) => new()
    {
        Name = "scene.sbt",
        Kind = ScriptTableKind.Dialogue,
        Lines = lines,
        BytesConsumed = 2 + lines.Sum(line => 2 + line.ByteCount)
    };

    /// <summary>Authors a decoded source line with optionally independent field ownership.</summary>
    /// <param name="index">The original source index, independent of list position.</param>
    /// <param name="text">Literal decoded content, including embedded LF or trailing CR.</param>
    /// <param name="fields">Optional original fields; null uses the format's existing tab split.</param>
    /// <returns>A line whose strings are retained by the resolver.</returns>
    private static ScriptLine Line(int index, string text, IReadOnlyList<string>? fields = null) => new()
    {
        Index = index,
        Text = text,
        Fields = fields ?? text.Split('\t'),
        ByteCount = text.Length,
        EndsWithNewLine = false
    };
}
