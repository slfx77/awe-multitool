using System.Text;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.CLI;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks script output bytes, captured parsed inputs and partial results through the real shared job.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class ScriptExportOperationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"AweMultitool.ScriptExport.{Guid.NewGuid():N}");

    /// <summary>Creates one private temporary root for small source tables and actual output files.</summary>
    public ScriptExportOperationTests() => Directory.CreateDirectory(_root);

    /// <summary>CLI and native requests preserve decoded text bytes, JSON field order/escaping and merged TSV formatting.</summary>
    /// <returns>Completion after actual output bytes from each supported table representation are checked.</returns>
    [Fact]
    public async Task CliAndGuiPreserveTextJsonAndTsvBytes()
    {
        var token = TestContext.Current.CancellationToken;
        var input = Path.Combine(_root, "input");
        var source = WriteTable(Path.Combine(input, "nested", "scene.sbt"), "say\tcafé", "stop");
        var table = ScriptTableFile.Parse(await File.ReadAllBytesAsync(source, token), "scene.sbt");
        var textRoot = Path.Combine(_root, "text");
        var jsonRoot = Path.Combine(_root, "json");
        var tsv = Path.Combine(_root, "merged", "all.tsv");

        Assert.Equal(0, ScriptCommand.Execute(input, textRoot, tsv, jsonRoot, false, false, token));

        var relative = Path.Combine("nested", "scene.sbt");
        var textPath = Path.Combine(textRoot, "nested", "scene.txt");
        var jsonPath = Path.Combine(jsonRoot, "nested", "scene.json");
        Assert.Equal(Encoding.UTF8.GetBytes("say\tcafé\nstop"), await File.ReadAllBytesAsync(textPath, token));
        var expectedJson = """
            {
              "name": "scene.sbt",
              "kind": "Script",
              "lineCount": 2,
              "lines": [
                {
                  "index": 0,
                  "text": "say\tcaf\u00E9",
                  "fields": [
                    "say",
                    "caf\u00E9"
                  ]
                },
                {
                  "index": 1,
                  "text": "stop",
                  "fields": [
                    "stop"
                  ]
                }
              ]
            }
            """.ReplaceLineEndings(Environment.NewLine);
        Assert.Equal(Encoding.UTF8.GetBytes(expectedJson), await File.ReadAllBytesAsync(jsonPath, token));
        Assert.Equal(Encoding.UTF8.GetBytes("file\tkind\tline\ttext\n" +
            $"{relative}\tScript\t0\tsay café\n{relative}\tScript\t1\tstop\n"),
            await File.ReadAllBytesAsync(tsv, token));
        var guiRoot = Path.Combine(_root, "gui");
        Assert.True(await new ScriptExportOperation().ExecuteAsync(
            new ScriptExportRequest(table, guiRoot, root: input, sourcePath: source), token));
        Assert.Equal(await File.ReadAllBytesAsync(textPath, token),
            await File.ReadAllBytesAsync(Path.Combine(guiRoot, "nested", "scene.txt"), token));
        Assert.True(await new ScriptExportOperation().ExecuteAsync(
            new ScriptExportRequest(table, guiRoot, asJson: true, root: input, sourcePath: source), token));
        Assert.Equal(await File.ReadAllBytesAsync(jsonPath, token),
            await File.ReadAllBytesAsync(Path.Combine(guiRoot, "nested", "scene.json"), token));
    }

    /// <summary>Dialogue filtering and non-table skipping keep the existing CLI output scope and successful exit code.</summary>
    /// <returns>Completion after filtered output and an empty merged TSV retain their established conventions.</returns>
    [Fact]
    public async Task CliDialogueFilterAndEmptyMergedOutputRemainCompatible()
    {
        var token = TestContext.Current.CancellationToken;
        var source = WriteTable(Path.Combine(_root, "input", "script.sbt"), "fade out");
        var output = Path.Combine(_root, "only-dialogue");
        var merged = Path.Combine(_root, "empty.tsv");
        Assert.Equal(0, ScriptCommand.Execute(source, output, merged, null, true, false, token));
        Assert.False(Directory.Exists(output));
        Assert.Equal("file\tkind\tline\ttext\n", await File.ReadAllTextAsync(merged, token));
        WriteTable(Path.Combine(_root, "input", "voice.sbt"), "Scene\tConver.\tThread\tNest\tSpeaker\tLine",
            "scene\ta\ta\ta\tspeaker\tHello");
        await File.WriteAllBytesAsync(Path.Combine(_root, "input", "save.sbt"), new byte[] { 0, 0, 1 }, token);

        Assert.Equal(0, ScriptCommand.Execute(Path.Combine(_root, "input"), output, null, null, true, false, token));

        Assert.Equal("voice.txt", Path.GetFileName(Assert.Single(Directory.GetFiles(output))));
        Assert.Contains("speaker\tHello", await File.ReadAllTextAsync(Path.Combine(output, "voice.txt"), token), StringComparison.Ordinal);
    }

    /// <summary>Captured levels and tables survive source deletion, retain relative directories and preserve named floating-point values.</summary>
    /// <returns>Completion after mixed parsed exports finish without rereading retired inputs.</returns>
    [Fact]
    public async Task CapturedMixedInputsKeepTheirOriginalLayoutAndData()
    {
        var token = TestContext.Current.CancellationToken;
        var sourceRoot = Path.Combine(_root, "source");
        var source = WriteTable(Path.Combine(sourceRoot, "game-b", "level1.sbt"), "retained text");
        var table = ScriptTableFile.Parse(await File.ReadAllBytesAsync(source, token), "level1.sbt");
        var level = new GamLevel
        {
            LevelId = "LEV1",
            Objects = [new GamObject("3GRO", [new GamProperty
            {
                Name = "ResetToStop", Kind = GamValueKind.Real, Raw = [0x7f, 0xc0, 0, 0]
            }], 0, true)]
        };
        var output = Path.Combine(_root, "output");
        var levelSource = Path.Combine(sourceRoot, "game-a", "level1.gam");
        var requests = new SequentialOperationRequest<ScriptExportRequest, bool>([
            new(level, output, sourceRoot, levelSource), new(table, output, root: sourceRoot, sourcePath: source)]);
        File.Delete(source);
        await using var job = new OwnedSequentialJob<ScriptExportRequest, bool>(new ScriptExportOperation());

        var result = await job.RunAsync(requests, cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Equal(2, result.Results.Count);
        Assert.All(result.Results, item => Assert.True(item.Result));
        using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(output, "game-a", "level1.json"), token));
        Assert.Equal("LEV1", json.RootElement.GetProperty("levelId").GetString());
        Assert.Equal("NaN", json.RootElement.GetProperty("objects")[0].GetProperty("properties").GetProperty("ResetToStop").GetString());
        Assert.Equal("retained text", await File.ReadAllTextAsync(Path.Combine(output, "game-b", "level1.txt"), token));
        Assert.Equal(Path.Combine(output, "level1.txt"), ScriptExportOperation.GuiDestination(
            Path.Combine(_root, "other"), source, output, ".txt"));
    }

    /// <summary>A real destination failure stops later items while preserving earlier files and their confirmed results.</summary>
    /// <returns>Completion after the mixed export retires with its original I/O failure.</returns>
    [Fact]
    public async Task WriteFailureKeepsCompletedFilesAndStopsTheRemainingPlan()
    {
        var token = TestContext.Current.CancellationToken;
        var first = Path.Combine(_root, "first.tsv");
        var blocked = Path.Combine(_root, "blocked");
        var last = Path.Combine(_root, "last.tsv");
        await File.WriteAllTextAsync(blocked, "existing file", token);
        await using var job = new OwnedSequentialJob<ScriptExportRequest, bool>(new ScriptExportOperation());

        var result = await job.RunAsync(new SequentialOperationRequest<ScriptExportRequest, bool>([
            new("confirmed", first), new("cannot write", Path.Combine(blocked, "child.tsv")), new("unwritten", last)]),
            cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Faulted, result.Outcome);
        Assert.IsAssignableFrom<IOException>(result.ExecutionFailure);
        Assert.True(Assert.Single(result.Results).Result);
        Assert.Equal("confirmed", await File.ReadAllTextAsync(first, token));
        Assert.Equal("existing file", await File.ReadAllTextAsync(blocked, token));
        Assert.False(File.Exists(last));
    }

    /// <summary>Pre-cancellation creates no output, and cancellation after a write keeps that file without starting another.</summary>
    /// <returns>Completion after both cancellation paths settle through the production operation and shared job.</returns>
    [Fact]
    public async Task CancellationPreservesConfirmedWrites()
    {
        var token = TestContext.Current.CancellationToken;
        var first = new ScriptExportRequest("confirmed", Path.Combine(_root, "first.tsv"));
        var second = new ScriptExportRequest("unwritten", Path.Combine(_root, "second.tsv"));
        var operation = new ScriptExportOperation();
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.ExecuteAsync(first, canceled.Token));
        Assert.False(File.Exists(first.OutputPath));
        await using var job = new OwnedSequentialJob<ScriptExportRequest, bool>(operation);

        var result = await job.RunAsync(new SequentialOperationRequest<ScriptExportRequest, bool>(
            [first, second], completed: _ => job.Cancel()), cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Canceled, result.Outcome);
        Assert.True(Assert.Single(result.Results).Result);
        Assert.Equal("confirmed", await File.ReadAllTextAsync(first.OutputPath, token));
        Assert.False(File.Exists(second.OutputPath));
    }

    /// <summary>Writes the actual length-prefixed XOR format using Latin-1 bytes shared with the fixture's Windows-1252 characters.</summary>
    /// <param name="path">The private source path to create.</param>
    /// <param name="lines">Authored lines without terminators.</param>
    /// <returns>The created source path.</returns>
    private static string WriteTable(string path, params string[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write((ushort)lines.Length);
        foreach (var line in lines)
        {
            var bytes = Encoding.Latin1.GetBytes(line + "\n");
            writer.Write((ushort)bytes.Length);
            for (var i = 0; i < bytes.Length; i++) bytes[i] ^= 0x30;
            writer.Write(bytes);
        }
        return path;
    }

    /// <summary>Deletes only this test's private temporary files after all asynchronous job scopes have retired.</summary>
    public void Dispose() => Directory.Delete(_root, recursive: true);
}
