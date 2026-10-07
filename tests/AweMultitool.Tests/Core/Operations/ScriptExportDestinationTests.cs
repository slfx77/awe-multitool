using System.Text;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.CLI;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks that real script batches retain every source when representation suffixes collide.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class ScriptExportDestinationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(),
        "AweMultitool.ScriptDestinations." + Guid.NewGuid().ToString("N"));

    /// <summary>Creates an isolated source and destination scope for authored table bytes.</summary>
    public ScriptExportDestinationTests() => Directory.CreateDirectory(_root);

    /// <summary>Actual same-stem tables keep distinct text and JSON outputs without stealing an authored suffix or changing TSV rows.</summary>
    /// <returns>Completion after both representations and the exact merged text are read back.</returns>
    [Fact]
    public async Task CliRetainsBothTablesAndReservesOriginalSuffixes()
    {
        var token = TestContext.Current.CancellationToken;
        var input = Path.Combine(_root, "input");
        var reserved = WriteTable(Path.Combine(input, "scene.entry-00000002.sb3"), "reserved");
        var first = WriteTable(Path.Combine(input, "scene.sb2"), "first");
        var second = WriteTable(Path.Combine(input, "scene.sbt"), "second");
        var original = await File.ReadAllBytesAsync(first, token);
        var output = Path.Combine(_root, "output");
        Directory.CreateDirectory(output);
        await File.WriteAllTextAsync(Path.Combine(output, "scene.entry-00000002-1.txt"), "previous export", token);
        var tsv = Path.Combine(output, "all.tsv");

        Assert.Equal(0, ScriptCommand.Execute(input, output, tsv, output, false, false, token));

        await AssertOutputs(output, "scene.entry-00000002", "scene.entry-00000002", Path.GetFileName(reserved), "reserved", token);
        await AssertOutputs(output, "scene.entry-00000002-1", "scene.entry-00000003", Path.GetFileName(first), "first", token);
        await AssertOutputs(output, "scene.entry-00000004", "scene.entry-00000005", Path.GetFileName(second), "second", token);
        Assert.False(File.Exists(Path.Combine(output, "scene.txt")));
        Assert.False(File.Exists(Path.Combine(output, "scene.json")));
        Assert.Equal(7, Directory.GetFiles(output).Length);
        Assert.Equal("file\tkind\tline\ttext\n" +
            "scene.entry-00000002.sb3\tScript\t0\treserved\n" +
            "scene.sb2\tScript\t0\tfirst\nscene.sbt\tScript\t0\tsecond\n",
            await File.ReadAllTextAsync(tsv, token));
        Assert.Equal(original, await File.ReadAllBytesAsync(first, token));
    }

    /// <summary>An explicit merged TSV filename stays exact while an overlapping independent output moves aside.</summary>
    /// <param name="extension">The table representation whose original path equals the TSV destination.</param>
    /// <returns>Completion after the merged file and both independent table outputs survive publication.</returns>
    [Theory]
    [InlineData(".txt")]
    [InlineData(".json")]
    public async Task ExplicitTsvPathIsReservedAcrossOverlappingOutputRoots(string extension)
    {
        var token = TestContext.Current.CancellationToken;
        var input = Path.Combine(_root, "input");
        WriteTable(Path.Combine(input, "scene.sbt"), "say first");
        var output = Path.Combine(_root, "output");
        var merged = Path.Combine(output, "scene" + extension);

        Assert.Equal(0, ScriptCommand.Execute(input, output, merged, output, false, false, token));

        Assert.Equal("file\tkind\tline\ttext\nscene.sbt\tScript\t0\tsay first\n",
            await File.ReadAllTextAsync(merged, token));
        var text = extension == ".txt" ? "scene.entry-00000000.txt" : "scene.txt";
        var json = extension == ".json" ? "scene.entry-00000001.json" : "scene.json";
        Assert.Equal("say first", await File.ReadAllTextAsync(Path.Combine(output, text), token));
        using var parsed = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(output, json), token));
        Assert.Equal("scene.sbt", parsed.RootElement.GetProperty("name").GetString());
        Assert.Equal("say first", parsed.RootElement.GetProperty("lines")[0].GetProperty("text").GetString());
        Assert.Equal(3, Directory.GetFiles(output).Length);
    }

    /// <summary>A table file cannot occupy a directory required by another representation or by the explicit TSV path.</summary>
    /// <param name="tsvInside">Whether TSV rather than JSON needs the colliding directory.</param>
    /// <returns>Completion after all original outputs survive the combined path reservation.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OverlappingOutputRootsReserveRequiredDirectories(bool tsvInside)
    {
        var token = TestContext.Current.CancellationToken;
        var input = Path.Combine(_root, "input");
        WriteTable(Path.Combine(input, "foo.sbt"), "preserved");
        var output = Path.Combine(_root, "output");
        var nested = Path.Combine(output, "foo.txt");
        var jsonRoot = tsvInside ? output : nested;
        var merged = Path.Combine(tsvInside ? nested : output, "all.tsv");

        Assert.Equal(0, ScriptCommand.Execute(input, output, merged, jsonRoot, false, false, token));

        Assert.True(Directory.Exists(nested));
        Assert.Equal("preserved", await File.ReadAllTextAsync(Path.Combine(output, "foo.entry-00000000.txt"), token));
        using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(jsonRoot, "foo.json"), token));
        Assert.Equal("preserved", json.RootElement.GetProperty("lines")[0].GetProperty("text").GetString());
        Assert.Equal("file\tkind\tline\ttext\nfoo.sbt\tScript\t0\tpreserved\n", await File.ReadAllTextAsync(merged, token));
        Assert.Equal(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>An exact TSV file cannot also serve as an explicit table output directory; refusal precedes all writes.</summary>
    [Fact]
    public void TsvFilenameCannotBecomeTheTableOutputDirectory()
    {
        var input = Path.Combine(_root, "input");
        WriteTable(Path.Combine(input, "scene.sbt"), "retained");
        var output = Path.Combine(_root, "output");
        var merged = Path.Combine(output, "all.tsv");

        var failure = Assert.Throws<ArgumentException>(() => ScriptCommand.Execute(input, output, merged,
            merged, false, false, TestContext.Current.CancellationToken));

        Assert.Contains("TSV output", failure.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(output));
    }

    /// <summary>Mixed GUI requests keep their exact captured sources and report labels after the original source has retired.</summary>
    /// <returns>Completion after a real shared job writes independent GAM and table JSON despite case-only stem equality.</returns>
    [Fact]
    public async Task MixedCapturedInputsKeepIdentityAndOriginalDirectories()
    {
        var token = TestContext.Current.CancellationToken;
        var input = Path.Combine(_root, "input");
        var tablePath = WriteTable(Path.Combine(input, "area", "SCENE.sbt"), "captured");
        var table = ScriptTableFile.Parse(await File.ReadAllBytesAsync(tablePath, token), "SCENE.sbt");
        var level = new GamLevel { LevelId = "LEV1", Objects = [] };
        var output = Path.Combine(_root, "output");
        ScriptExportRequest[] original =
        [
            new(level, output, input, Path.Combine(input, "area", "scene.gam")),
            new(table, output, asJson: true, root: input, sourcePath: tablePath),
            new(table, output, asJson: true, root: input, sourcePath: Path.Combine(input, "other", "SCENE.sbt"))
        ];
        var plan = ScriptExportDestinations.Plan(original, token);
        for (var index = 0; index < original.Length; index++)
        {
            Assert.Same(original[index].Level, plan[index].Level);
            Assert.Same(original[index].Table, plan[index].Table);
            Assert.Equal(original[index].SourcePath, plan[index].SourcePath);
            Assert.Equal(original[index].Root, plan[index].Root);
            Assert.Equal(original[index].OutputPath, plan[index].OutputPath);
            Assert.Equal(original[index].AsJson, plan[index].AsJson);
            Assert.Null(original[index].PlannedDestination);
        }
        File.Delete(tablePath);
        await using var job = new OwnedSequentialJob<ScriptExportRequest, bool>(new ScriptExportOperation());

        var result = await job.RunAsync(new SequentialOperationRequest<ScriptExportRequest, bool>(plan),
            cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Equal(3, result.Results.Count);
        Assert.All(result.Results, item => Assert.True(item.Result));
        using var gam = JsonDocument.Parse(await File.ReadAllBytesAsync(
            Path.Combine(output, "area", "scene.entry-00000000.json"), token));
        Assert.Equal("LEV1", gam.RootElement.GetProperty("levelId").GetString());
        foreach (var path in new[] { Path.Combine(output, "area", "SCENE.entry-00000001.json"),
                     Path.Combine(output, "other", "SCENE.json") })
        {
            using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(path, token));
            Assert.Equal("captured", json.RootElement.GetProperty("lines")[0].GetProperty("text").GetString());
        }
        Assert.False(File.Exists(tablePath));
        Assert.Equal(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Portable directory comparison prevents aliases while unique names, compound suffixes and authored spelling remain unchanged.</summary>
    [Fact]
    public void EquivalentDirectoriesShareReservationsWithoutRenamingUniquePaths()
    {
        var upper = Path.Combine(_root, "Output", "Area");
        var lower = Path.Combine(_root, "output", "area");
        string[] original =
        [
            Path.Combine(upper, "scene.json"), Path.Combine(lower, "SCENE.json"),
            Path.Combine(upper, "scene.entry-00000000.json"), Path.Combine(lower, "scene~2.json"),
            Path.Combine(upper, "actor.def.txt"), Path.Combine(lower, "actor.script.txt")
        ];

        var plan = ScriptExportDestinations.PlanPaths(original, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Path.Combine(upper, "scene.entry-00000000-1.json"), plan[0]);
        Assert.Equal(Path.Combine(lower, "SCENE.entry-00000001.json"), plan[1]);
        Assert.Equal(original.Skip(2), plan.Skip(2));
        Assert.Equal(6, plan.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.False(Directory.Exists(upper));
        Assert.False(Directory.Exists(lower));
    }

    /// <summary>Planning and item cancellation preserve prior outputs, and recoverable failures still allow later planned writes.</summary>
    /// <returns>Completion after the existing recovery adapter executes the captured collision plan.</returns>
    [Fact]
    public async Task PlannedBatchPreservesCancellationOverwriteAndPartialSuccess()
    {
        var token = TestContext.Current.CancellationToken;
        var blocked = Path.Combine(_root, "blocked");
        await File.WriteAllTextAsync(blocked, "keep", token);
        ScriptExportRequest[] requests =
        [
            new("first", Path.Combine(_root, "same.txt")),
            new("unwritable", Path.Combine(blocked, "child.txt")),
            new("last", Path.Combine(_root, "same.txt"))
        ];
        var plan = ScriptExportDestinations.Plan(requests, token);
        var firstPath = ScriptExportOperation.Destination(plan[0]);
        await File.WriteAllTextAsync(firstPath, "previous", token);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        var failure = Assert.Throws<OperationCanceledException>(() => ScriptExportDestinations.Plan(requests, canceled.Token));
        Assert.Equal(canceled.Token, failure.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ScriptExportOperation().ExecuteAsync(plan[0], canceled.Token));
        Assert.Equal("previous", await File.ReadAllTextAsync(firstPath, token));
        Assert.All(requests, request => Assert.Null(request.PlannedDestination));
        var operation = new RecoverableOperation<ScriptExportRequest, bool>(new ScriptExportOperation(),
            static error => error is IOException or UnauthorizedAccessException);
        await using var job = new OwnedSequentialJob<ScriptExportRequest, OperationAttempt<bool>>(operation);

        var result = await job.RunAsync(new SequentialOperationRequest<ScriptExportRequest, OperationAttempt<bool>>(plan),
            cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Equal(3, result.Results.Count);
        Assert.True(result.Results[0].Result.IsSuccess);
        Assert.False(result.Results[1].Result.IsSuccess);
        Assert.True(result.Results[2].Result.IsSuccess);
        Assert.Same(plan[1], result.Results[1].Input);
        Assert.Equal("first", await File.ReadAllTextAsync(firstPath, token));
        Assert.Equal("last", await File.ReadAllTextAsync(ScriptExportOperation.Destination(plan[2]), token));
        Assert.Equal("keep", await File.ReadAllTextAsync(blocked, token));
        Assert.Equal(3, Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Checks independently expected table text and JSON source identity at their planned basenames.</summary>
    private static async Task AssertOutputs(string directory, string textStem, string jsonStem, string sourceName,
        string text, CancellationToken token)
    {
        Assert.Equal(text, await File.ReadAllTextAsync(Path.Combine(directory, textStem + ".txt"), token));
        using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(directory, jsonStem + ".json"), token));
        Assert.Equal(sourceName, json.RootElement.GetProperty("name").GetString());
        Assert.Equal(text, json.RootElement.GetProperty("lines")[0].GetProperty("text").GetString());
    }

    /// <summary>Writes one actual length-prefixed XOR table without depending on the export implementation.</summary>
    private static string WriteTable(string path, string line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write((ushort)1);
        var bytes = Encoding.Latin1.GetBytes(line + "\n");
        writer.Write((ushort)bytes.Length);
        for (var index = 0; index < bytes.Length; index++) bytes[index] ^= 0x30;
        writer.Write(bytes);
        return path;
    }

    /// <summary>Removes only this test instance's generated inputs and completed outputs.</summary>
    public void Dispose() => Directory.Delete(_root, recursive: true);
}
