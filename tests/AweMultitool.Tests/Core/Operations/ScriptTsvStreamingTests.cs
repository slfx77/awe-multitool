using System.Globalization;
using System.Text;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks streamed TSV bytes and publication failure isolation.</summary>
public sealed class ScriptTsvStreamingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"AweMultitool.StreamingTsv.{Guid.NewGuid():N}");

    /// <summary>Creates an isolated root for actual staging and replacement checks.</summary>
    public ScriptTsvStreamingTests() => Directory.CreateDirectory(_root);

    /// <summary>Streaming and legacy row APIs retain literal paths, quotes, line endings, culture and UTF-8 without a BOM.</summary>
    /// <returns>Completion after merged bytes match a manually specified legacy representation.</returns>
    [Fact]
    public async Task StreamedRowsPreserveLegacyLiteralFieldsAndEncoding()
    {
        var token = TestContext.Current.CancellationToken;
        var destination = Path.Combine(_root, "all.tsv");
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NegativeSign = "minus";
        var previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
        try
        {
            var longText = new string('x', 65_535) + "😀 café\t\"quoted\"\r\nnext";
            var first = Table(ScriptTableKind.Dialogue, Line(-7, longText), Line(42, ""));
            var second = Table(ScriptTableKind.Script, Line(0, "stop\t\t☃"));
            const string relative = "nested\tfile\nname.sbt";
            var firstRows = $"{relative}\tDialogue\tminus7\t" + longText.Replace('\t', ' ') +
                $"\n{relative}\tDialogue\t42\t\n";
            const string secondRows = "last.sb3\tScript\t0\tstop  ☃\n";
            Assert.Equal(firstRows, ScriptTableExport.TsvRows(first, relative));
            Assert.Equal(secondRows, ScriptTableExport.TsvRows(second, "last.sb3"));

            await ScriptTableExport.WriteTsvAsync(destination,
                [(first, relative), (Table(ScriptTableKind.Script), "empty.sbt"), (second, "last.sb3")], token);

            Assert.Equal(Encoding.UTF8.GetBytes("file\tkind\tline\ttext\n" + firstRows + secondRows),
                await File.ReadAllBytesAsync(destination, token));
            Assert.Equal(destination, Assert.Single(Directory.GetFiles(_root)));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    /// <summary>A producer is consumed once, stops on failure and retains completed text/JSON exports without partial TSV.</summary>
    /// <param name="cancel">Whether the producer cancels between tables instead of throwing an I/O failure.</param>
    /// <param name="existing">Whether a previous TSV must survive the interrupted replacement.</param>
    /// <returns>Completion after producer disposal, independent output retention and temporary-file cleanup.</returns>
    /// <remarks>The local Produce iterator publishes text and JSON before yielding one captured table, then
    /// interrupts the next request and records disposal in its finally block.</remarks>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task InterruptedProducerPreservesIndependentOutputsAndPreviousMergedFile(bool cancel, bool existing)
    {
        var token = TestContext.Current.CancellationToken;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var destination = Path.Combine(_root, "merged.tsv");
        byte[] previous = [0xef, 0xbb, 0xbf, 0x00, 0xff];
        if (existing) await File.WriteAllBytesAsync(destination, previous, token);
        var table = Table(ScriptTableKind.Script, Line(0, new string('x', 65_535) + " café"));
        var text = Path.Combine(_root, "first.txt");
        var json = Path.Combine(_root, "first.json");
        var starts = 0;
        var disposed = false;
        var secondReturned = false;

        if (cancel)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                ScriptTableExport.WriteTsvAsync(destination, Produce(), cancellation.Token));
        }
        else
        {
            var error = await Assert.ThrowsAsync<IOException>(() =>
                ScriptTableExport.WriteTsvAsync(destination, Produce(), cancellation.Token));
            Assert.Equal("table producer failed", error.Message);
        }

        Assert.Equal(1, starts);
        Assert.True(disposed);
        Assert.False(secondReturned);
        Assert.Equal(table.Lines[0].Text, await File.ReadAllTextAsync(text, token));
        Assert.Contains("\"lineCount\": 1", await File.ReadAllTextAsync(json, token), StringComparison.Ordinal);
        Assert.Equal(existing, File.Exists(destination));
        if (existing) Assert.Equal(previous, await File.ReadAllBytesAsync(destination, token));
        Assert.Equal(existing ? 3 : 2, Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Length);

        // Publish independent outputs, yield one table, then fail the next request and record disposal.
        IEnumerable<(ScriptTable Table, string RelativePath)> Produce()
        {
            starts++;
            Assert.Equal(1, starts);
            try
            {
                ScriptExportOperation.Execute(new ScriptExportRequest(table, text), cancellation.Token);
                ScriptExportOperation.Execute(new ScriptExportRequest(table, json, asJson: true), cancellation.Token);
                yield return (table, "first.sbt");
                if (!cancel) throw new IOException("table producer failed");
                cancellation.Cancel();
                cancellation.Token.ThrowIfCancellationRequested();
                secondReturned = true;
                yield return (table, "second.sbt");
            }
            finally
            {
                disposed = true;
            }
        }
    }

    /// <summary>A canceled request never starts its lazy producer or creates the output directory.</summary>
    /// <returns>Completion after cancellation is observed before staging or enumeration.</returns>
    /// <remarks>The local Produce iterator records any attempt to fetch its empty table, proving that
    /// pre-cancellation prevents producer execution as well as filesystem changes.</remarks>
    [Fact]
    public async Task PreCancellationDoesNotEnumerateOrCreateOutputDirectory()
    {
        var token = TestContext.Current.CancellationToken;
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        var directory = Path.Combine(_root, "missing");
        var started = false;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ScriptTableExport.WriteTsvAsync(Path.Combine(directory, "all.tsv"), Produce(), canceled.Token));

        Assert.False(started);
        Assert.False(Directory.Exists(directory));

        // Record any attempt to fetch a table when cancellation should prevent enumeration.
        IEnumerable<(ScriptTable Table, string RelativePath)> Produce()
        {
            started = true;
            yield return (Table(ScriptTableKind.Script), "empty.sbt");
        }
    }

    /// <summary>Creates a captured table without a second parse or installed game files.</summary>
    /// <param name="kind">The exact kind written to each row.</param>
    /// <param name="lines">Authored lines in serialization order.</param>
    /// <returns>A complete borrowed table for the serializer.</returns>
    private static ScriptTable Table(ScriptTableKind kind, params ScriptLine[] lines) => new()
    {
        Name = "captured.sbt",
        Kind = kind,
        Lines = lines,
        BytesConsumed = 0
    };

    /// <summary>Creates a line with its source index independent of list position.</summary>
    /// <param name="index">The source row index.</param>
    /// <param name="text">Authored text before TSV tab substitution.</param>
    /// <returns>A captured line with its original fields.</returns>
    private static ScriptLine Line(int index, string text) => new()
    {
        Index = index,
        Text = text,
        Fields = text.Split('\t'),
        ByteCount = 0,
        EndsWithNewLine = false
    };

    /// <summary>Removes only this test's temporary root after writes and iterator disposal finish.</summary>
    public void Dispose() => Directory.Delete(_root, recursive: true);
}
