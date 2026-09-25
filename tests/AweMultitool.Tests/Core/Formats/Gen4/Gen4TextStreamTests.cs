using System.Text;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Gen4;

namespace AweMultitool.Tests.Core.Formats.Gen4;

/// <summary>Checks incremental generation-4 text parsing against independently specified source-line semantics.</summary>
public sealed class Gen4TextStreamTests
{
    /// <summary>Definition parsing preserves source rows, internal CR, equals signs and case-insensitive last assignment.</summary>
    [Fact]
    public void DefinitionsRetainDuplicateKeysAndLfOnlyLineSemantics()
    {
        var bytes = Encoding.Latin1.GetBytes(" \t\rKey=first=part\r \t\r\nCAPTION=caf\u00e9 \u0080\r\n caption=last \r inside \r\n= \t\r\nno equals\rline\n\t\r\n");
        using var input = new Gen4TextProbeStream(bytes);
        var actual = DefFile.Parse(input, "example.def", TestContext.Current.CancellationToken);
        Assert.Equal("example.def", actual.Name);
        Assert.Equal([new Gen4Property("Key", "first=part"), new Gen4Property("CAPTION", "café €"),
            new Gen4Property("caption", "last \r inside"), new Gen4Property("", "")], actual.Entries);
        Assert.Equal("last \r inside", actual.Value("CaPtIoN"));
        Assert.Equal(["Key", "CAPTION", ""], actual.Resolved.Keys);
        Assert.Equal(actual.Entries, DefFile.Parse(bytes, "example.def").Entries);
        Assert.Equal(actual.Entries, DefFile.ParseText(Windows1252.GetString(bytes), "example.def").Entries);
        Assert.False(input.WasDisposed);
        Assert.True(input.ReadCalls > 10);
        Assert.Empty(DefFile.Parse(input, "eof.def", TestContext.Current.CancellationToken).Entries);
    }

    /// <summary>Every Windows-1252 high byte survives per-line decoding, including the five intentionally undefined bytes.</summary>
    [Fact]
    public void AllHighBytesUseWindows1252InDefinitionsAndScripts()
    {
        const string special = "€\u0081‚ƒ„…†‡ˆ‰Š‹Œ\u008dŽ\u008f\u0090‘’“”•–—˜™š›œ\u009džŸ";
        var highBytes = Enumerable.Range(0x80, 128).Select(static value => (byte)value).ToArray();
        var expected = special + new string(Enumerable.Range(0xa0, 96).Select(static value => (char)value).ToArray());
        using var definition = new Gen4TextProbeStream("value="u8.ToArray().Concat(highBytes).ToArray(), 7);
        using var script = new Gen4TextProbeStream("print "u8.ToArray().Concat(highBytes).ToArray(), 7);
        Assert.Equal(expected, DefFile.Parse(definition, "all.def", TestContext.Current.CancellationToken).Value("value"));
        var parsed = Gen4ScriptFile.Parse(script, "all.txt", TestContext.Current.CancellationToken);
        Assert.Equal("print " + expected, Assert.Single(parsed.Lines).Raw);
        Assert.Equal(["print", expected], parsed.Lines[0].Tokens);
        Assert.True(parsed.IsRecognizedScript);
        Assert.False(definition.WasDisposed);
        Assert.False(script.WasDisposed);
    }

    /// <summary>Script raw lines preserve leading spaces, trailing spaces and internal CR while token and label rules stay unchanged.</summary>
    [Fact]
    public void ScriptsPreserveRawTextTokensLabelsAndLegacyOverloads()
    {
        const string text = "\r\r  *Start\targ\r\r\n \tPrInT \"café €\"  \r\n\t\r\n\u00a0set\tx\ry\nwait 1\r";
        var bytes = Encoding.Latin1.GetBytes(text.Replace('€', '\u0080'));
        using var input = new Gen4TextProbeStream(bytes, 2);
        var actual = Gen4ScriptFile.Parse(input, "example.txt", TestContext.Current.CancellationToken);
        Assert.Equal("example.txt", actual.Name);
        Assert.Equal(["  *Start\targ", " \tPrInT \"café €\"  ", "\u00a0set\tx\ry", "wait 1"], actual.Lines.Select(static line => line.Raw));
        Assert.True(actual.Lines[0].IsLabel);
        Assert.Null(actual.Lines[0].Verb);
        Assert.Equal(["*Start", "arg"], actual.Lines[0].Tokens);
        Assert.Equal(["PrInT", "\"café", "€\""], actual.Lines[1].Tokens);
        Assert.Equal(["set", "x\ry"], actual.Lines[2].Tokens);
        Assert.True(actual.IsRecognizedScript);
        AssertScriptsEqual(actual, Gen4ScriptFile.Parse(bytes, "example.txt"));
        AssertScriptsEqual(actual, Gen4ScriptFile.ParseText(text, "example.txt"));
        Assert.False(input.WasDisposed);
        var empty = Gen4ScriptFile.Parse(input, "eof.txt", TestContext.Current.CancellationToken);
        Assert.True(empty.IsEmpty);
        Assert.False(empty.IsRecognizedScript);
    }

    /// <summary>Classification retains empty, label, unknown-verb and unusual-whitespace distinctions independently of stream chunking.</summary>
    /// <param name="text">The decoded source fixture.</param>
    /// <param name="recognized">The existing recognized-script classification.</param>
    /// <param name="empty">Whether the parser retains no nonblank lines.</param>
    [Theory]
    [InlineData("", false, true)]
    [InlineData("\r\n \t\r\n\u00a0", false, true)]
    [InlineData("*label", true, false)]
    [InlineData("print hello\nWAIT 1\n", true, false)]
    [InlineData("print hello\nUnknown command", false, false)]
    [InlineData("print\rwait 1", false, false)]
    [InlineData("print\vhello", false, false)]
    [InlineData("\vprint hello", true, false)]
    [InlineData("print\u00a0hello", false, false)]
    [InlineData("A sentence.", false, false)]
    public void RecognitionMatchesExistingPolicy(string text, bool recognized, bool empty)
    {
        using var input = new Gen4TextProbeStream(Encoding.Latin1.GetBytes(text), 1);
        var parsed = Gen4ScriptFile.Parse(input, "classification.txt", TestContext.Current.CancellationToken);
        Assert.Equal(recognized, parsed.IsRecognizedScript);
        Assert.Equal(empty, parsed.IsEmpty);
        Assert.Equal(recognized, Gen4ScriptFile.IsScript(text));
        Assert.Equal(recognized, Gen4ScriptFile.ParseText(text, "classification.txt").IsRecognizedScript);
    }

    /// <summary>Large valid lines spanning many read buffers are retained without a format-specific length cap.</summary>
    [Fact]
    public void LongLinesAndTrailingEmptyLinesRemainComplete()
    {
        var value = new string('x', 200_000);
        using var definition = new Gen4TextProbeStream(Encoding.ASCII.GetBytes("value=" + value + "\n"), 997);
        using var script = new Gen4TextProbeStream(Encoding.ASCII.GetBytes("print " + value + "\n"), 997);
        Assert.Equal(value, DefFile.Parse(definition, "large.def", TestContext.Current.CancellationToken).Value("value"));
        var parsed = Gen4ScriptFile.Parse(script, "large.txt", TestContext.Current.CancellationToken);
        Assert.Equal(value, Assert.Single(parsed.Lines).Tokens[1]);
        Assert.True(parsed.IsRecognizedScript);
    }

    /// <summary>Cancellation and read errors propagate while the input remains owned by its caller.</summary>
    /// <param name="script">Whether to exercise the script reader instead of the definition reader.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancellationAndFailureDoNotDisposeBorrowedStreams(bool script)
    {
        var payload = Encoding.ASCII.GetBytes(script ? "print first\nwait 2\n" : "first=1\nsecond=2\n");
        using var preCanceled = new Gen4TextProbeStream(payload);
        Assert.Throws<OperationCanceledException>(() => Parse(preCanceled, script, new CancellationToken(canceled: true)));
        Assert.Equal(0, preCanceled.ReadCalls);
        Assert.False(preCanceled.WasDisposed);
        using var cancellation = new CancellationTokenSource();
        using var input = new Gen4TextProbeStream(payload, 3, reads => { if (reads == 4) cancellation.Cancel(); });
        Assert.Throws<OperationCanceledException>(() => Parse(input, script, cancellation.Token));
        Assert.Equal(4, input.ReadCalls);
        Assert.False(input.WasDisposed);
        using var failing = new Gen4TextProbeStream(payload) { FailReadCall = 4 };
        Assert.Throws<IOException>(() => Parse(failing, script, TestContext.Current.CancellationToken));
        Assert.False(failing.WasDisposed);
    }

    /// <summary>Runs either reader through the same lifetime and cancellation assertions.</summary>
    /// <param name="input">The borrowed input.</param>
    /// <param name="script">Whether to parse script syntax.</param>
    /// <param name="token">The cancellation token under test.</param>
    private static void Parse(Stream input, bool script, CancellationToken token)
    {
        if (script) _ = Gen4ScriptFile.Parse(input, "test.txt", token);
        else _ = DefFile.Parse(input, "test.def", token);
    }

    /// <summary>Compares retained raw lines and tokens rather than record equality over independently allocated token arrays.</summary>
    /// <param name="expected">The already independently checked parse.</param>
    /// <param name="actual">The alternate API result.</param>
    private static void AssertScriptsEqual(Gen4ScriptFile expected, Gen4ScriptFile actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.IsRecognizedScript, actual.IsRecognizedScript);
        Assert.Equal(expected.Lines.Count, actual.Lines.Count);
        for (var index = 0; index < expected.Lines.Count; index++)
        {
            Assert.Equal(expected.Lines[index].Raw, actual.Lines[index].Raw);
            Assert.Equal(expected.Lines[index].Verb, actual.Lines[index].Verb);
            Assert.Equal(expected.Lines[index].IsLabel, actual.Lines[index].IsLabel);
            Assert.Equal(expected.Lines[index].Tokens, actual.Lines[index].Tokens);
        }
    }
}
