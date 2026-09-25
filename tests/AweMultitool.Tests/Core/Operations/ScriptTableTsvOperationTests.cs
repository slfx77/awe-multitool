using System.Text;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks merged-table byte compatibility, captured selection and atomic failure behavior through the registered operation.</summary>
public sealed class ScriptTableTsvOperationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"AweMultitool.ScriptTableTsv.{Guid.NewGuid():N}");

    /// <summary>Creates a private directory containing only this case's output files.</summary>
    public ScriptTableTsvOperationTests() => Directory.CreateDirectory(_root);

    /// <summary>Copied selections preserve duplicate source names, authored indices, Unicode and the CLI's unescaped quote/newline/tab policy.</summary>
    /// <returns>Completion after exact BOM-free bytes match the established row representation.</returns>
    [Fact]
    public async Task CapturedSelectionPreservesOrderedLegacyBytes()
    {
        var token = TestContext.Current.CancellationToken;
        var first = Table(ScriptTableKind.Script, [Line(3, "say\t\"café\"\nnext")]);
        var second = Table(ScriptTableKind.Dialogue, [Line(8, "speaker\tHello\r\nworld")]);
        var selection = new List<(ScriptTable Table, string RelativePath)>
        {
            (first, "nested/duplicate.sbt"), (second, "nested/duplicate.sbt")
        };
        var output = Path.Combine(_root, "merged.tsv");
        var request = new ScriptTableTsvRequest(selection, output);
        selection.Clear();

        Assert.True(await AweOperations.ExportScriptTsvAsync(request, token));

        const string expected = "file\tkind\tline\ttext\n" +
            "nested/duplicate.sbt\tScript\t3\tsay \"café\"\nnext\n" +
            "nested/duplicate.sbt\tDialogue\t8\tspeaker Hello\r\nworld\n";
        Assert.Equal(Encoding.UTF8.GetBytes(expected), await File.ReadAllBytesAsync(output, token));
        Assert.Equal(ScriptTableExport.TsvHeader + ScriptTableExport.TsvRows(first, "nested/duplicate.sbt") +
            ScriptTableExport.TsvRows(second, "nested/duplicate.sbt"), expected);
    }

    /// <summary>An empty captured plan retains the CLI's valid header-only merged output.</summary>
    /// <returns>Completion after the registered writer publishes the header and no synthetic rows.</returns>
    [Fact]
    public async Task EmptyPlanPublishesHeaderOnly()
    {
        var token = TestContext.Current.CancellationToken;
        var output = Path.Combine(_root, "empty.tsv");

        Assert.True(await AweOperations.ExportScriptTsvAsync(new([], output), token));

        Assert.Equal("file\tkind\tline\ttext\n", await File.ReadAllTextAsync(output, token));
    }

    /// <summary>Explicit no-replace admission preserves existing bytes; the compatibility default subsequently replaces them atomically.</summary>
    /// <returns>Completion after both overwrite policies use the same registered streaming operation.</returns>
    [Fact]
    public async Task OverwritePolicyPreservesExistingOutputUntilAllowed()
    {
        var token = TestContext.Current.CancellationToken;
        var output = Path.Combine(_root, "existing.tsv");
        await File.WriteAllTextAsync(output, "prior bytes", token);
        var table = Table(ScriptTableKind.Script, [Line(0, "replacement")]);

        await Assert.ThrowsAnyAsync<IOException>(() => AweOperations.ExportScriptTsvAsync(
            new([(table, "source.sbt")], output, overwrite: false), token));

        Assert.Equal("prior bytes", await File.ReadAllTextAsync(output, token));
        Assert.Single(Directory.GetFiles(_root));
        Assert.True(await AweOperations.ExportScriptTsvAsync(new([(table, "source.sbt")], output), token));
        Assert.Equal("file\tkind\tline\ttext\nsource.sbt\tScript\t0\treplacement\n",
            await File.ReadAllTextAsync(output, token));
        Assert.Single(Directory.GetFiles(_root));
    }

    /// <summary>Both pre-admission cancellation and cancellation after one serialized row retain the prior destination and remove staging files.</summary>
    /// <param name="beforeWriting">Whether cancellation occurs before execution rather than during row enumeration.</param>
    /// <returns>Completion after cancellation propagates through the registered handler without partial publication.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationPreservesExistingOutput(bool beforeWriting)
    {
        var token = TestContext.Current.CancellationToken;
        var output = Path.Combine(_root, "existing.tsv");
        await File.WriteAllTextAsync(output, "prior bytes", token);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var lines = new CancelingScriptTableLines([Line(0, "written to staging"), Line(1, "must not publish")], cancellation);
        var request = new ScriptTableTsvRequest([(Table(ScriptTableKind.Script, lines), "source.sbt")], output);
        if (beforeWriting) await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AweOperations.ExportScriptTsvAsync(request, cancellation.Token));

        Assert.Equal(beforeWriting ? 0 : 1, lines.CompletedRows);
        Assert.Equal("prior bytes", await File.ReadAllTextAsync(output, token));
        Assert.Single(Directory.GetFiles(_root));
    }

    /// <summary>Strict UTF-8 rejects malformed decoded text without publishing a valid prefix or losing an existing file.</summary>
    /// <returns>Completion after the real staged serializer fails and removes its private temporary output.</returns>
    [Fact]
    public async Task EncodingFailurePreservesExistingOutput()
    {
        var token = TestContext.Current.CancellationToken;
        var output = Path.Combine(_root, "existing.tsv");
        await File.WriteAllTextAsync(output, "prior bytes", token);
        var table = Table(ScriptTableKind.Script, [Line(0, "valid prefix"), Line(1, "unpaired \ud800")]);

        await Assert.ThrowsAsync<EncoderFallbackException>(() => AweOperations.ExportScriptTsvAsync(
            new([(table, "source.sbt")], output), token));

        Assert.Equal("prior bytes", await File.ReadAllTextAsync(output, token));
        Assert.Single(Directory.GetFiles(_root));
    }

    /// <summary>A factory remains untouched during capture and pre-cancellation, then executes once within the worker's staging lifetime.</summary>
    /// <returns>Completion after the deferred source uses the same ordered row bytes as a copied selection.</returns>
    [Fact]
    public async Task ProducerIsDeferredUntilStagingAndInvokedOnce()
    {
        var token = TestContext.Current.CancellationToken;
        var output = Path.Combine(_root, "deferred.tsv");
        var calls = 0;
        var request = ScriptTableTsvRequest.FromProducer(producerToken =>
        {
            calls++;
            Assert.Equal(token, producerToken);
            Assert.True(Thread.CurrentThread.IsThreadPoolThread);
            Assert.Single(Directory.GetFiles(_root, ".multitool-export-*.tmp"));
            return new[] { (Table(ScriptTableKind.Script, [Line(0, "deferred")]), "source.sbt") };
        }, output);
        Assert.Equal(0, calls);
        Assert.Null(request.Tables);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AweOperations.ExportScriptTsvAsync(request, canceled.Token));
        Assert.Equal(0, calls);
        Assert.Empty(Directory.GetFiles(_root));
        Assert.True(await AweOperations.ExportScriptTsvAsync(request, token));

        Assert.Equal(1, calls);
        Assert.Equal("file\tkind\tline\ttext\nsource.sbt\tScript\t0\tdeferred\n",
            await File.ReadAllTextAsync(output, token));
    }

    /// <summary>A bounded producer failure after lending a table retires its enumerator without publishing a prefix over prior output.</summary>
    /// <returns>Completion after the producer's original failure and staging cleanup both reach the caller.</returns>
    [Fact]
    public async Task ProducerFailureRetiresEnumerationAndPreservesExistingOutput()
    {
        var token = TestContext.Current.CancellationToken;
        var output = Path.Combine(_root, "existing.tsv");
        await File.WriteAllTextAsync(output, "prior bytes", token);
        var calls = 0;
        var retired = false;
        var request = ScriptTableTsvRequest.FromProducer(_ =>
        {
            calls++;
            return Produce();
        }, output);

        var failure = await Assert.ThrowsAsync<InvalidDataException>(() =>
            AweOperations.ExportScriptTsvAsync(request, token));

        Assert.Equal("Later source failed.", failure.Message);
        Assert.Equal(1, calls);
        Assert.True(retired);
        Assert.Equal("prior bytes", await File.ReadAllTextAsync(output, token));
        Assert.Single(Directory.GetFiles(_root));

        // The first table is borrowed only until the serializer asks for the next source.
        IEnumerable<(ScriptTable Table, string RelativePath)> Produce()
        {
            try
            {
                yield return (Table(ScriptTableKind.Script, [Line(0, "partial rows")]), "source.sbt");
                throw new InvalidDataException("Later source failed.");
            }
            finally
            {
                retired = true;
            }
        }
    }

    /// <summary>Creates a small borrowed table without an on-disk source so export cannot rely on reopening paths.</summary>
    /// <param name="kind">The authored script or dialogue row shape.</param>
    /// <param name="lines">The retained rows, optionally instrumented to cancel during enumeration.</param>
    /// <returns>A decoded table retaining the supplied exact row collection.</returns>
    private static ScriptTable Table(ScriptTableKind kind, IReadOnlyList<ScriptLine> lines) =>
        new() { Name = "source.sbt", Kind = kind, Lines = lines, BytesConsumed = 0 };

    /// <summary>Creates one decoded line with its authored index and text controls intact.</summary>
    /// <param name="index">The original row index, which need not start at zero.</param>
    /// <param name="text">Decoded text used verbatim apart from the established TSV tab substitution.</param>
    /// <returns>A small complete line value for the production serializer.</returns>
    private static ScriptLine Line(int index, string text) =>
        new() { Index = index, Text = text, Fields = text.Split('\t'), ByteCount = 0, EndsWithNewLine = true };

    /// <summary>Removes only this case's private outputs after asynchronous writes have retired.</summary>
    public void Dispose() => Directory.Delete(_root, recursive: true);
}
