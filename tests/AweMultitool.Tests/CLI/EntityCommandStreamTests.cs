using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Tests.Core.Formats.Gen4;
using AweMultitool.Tests.Core.Operations;
using Spectre.Console;

namespace AweMultitool.Tests.CLI;

/// <summary>Preserves observable entity-command identities, outputs and exits after bounded binary level reads.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class EntityCommandStreamTests
{
    /// <summary>Duplicate level names retain their relative destinations, source offsets and incomplete-read reporting.</summary>
    [Fact]
    public void DirectoryOutputsKeepRelativeIdentityAndOriginalJsonFields()
    {
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        var output = Path.Combine(directory.Root, "text");
        var json = Path.Combine(directory.Root, "json");
        var grid = Path.Combine(directory.Root, "grid");
        var complete = Gen4StreamFixture.MixedLevel();
        Write(input, Path.Combine("area-a", "Levelfile", "shared"), complete);
        Write(input, Path.Combine("area-b", "LEVELFILE", "shared"), Gen4StreamFixture.IncompleteLevel());

        var result = CaptureOutput(() => EntityCommand.Execute(
            input, output, json, grid, true, TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("2 level file(s), 1 consuming every byte, 4 object(s), 3 propertie(s)", result.Output);
        Assert.Contains("1 level file(s) stopped short", result.Output);
        Assert.Contains($"shared 3 object(s), {complete.Length} of {complete.Length} byte(s), walk grid marked", result.Output);
        Assert.Equal(2, Directory.GetFiles(output, "*.txt", SearchOption.AllDirectories).Length);
        Assert.Equal(2, Directory.GetFiles(json, "*.json", SearchOption.AllDirectories).Length);
        var text = File.ReadAllText(Path.Combine(output, "area-a", "Levelfile", "shared.txt"));
        Assert.StartsWith($"# shared, version 260, {complete.Length} of {complete.Length} byte(s)\n", text);
        Assert.Contains("offset\tcode\tclass\tname\ttail\tanim\tprops\n", text);
        Assert.Contains("40\tSPRT\tCGAMEOBJECT_C2DSPRITE_DERIVED\tcafé\t240\t0\t2\n", text);

        using var first = JsonDocument.Parse(File.ReadAllText(Path.Combine(json, "area-a", "Levelfile", "shared.json")));
        var level = first.RootElement;
        Assert.Equal(["name", "version", "complete", "hasWalkGrid", "objects"],
            level.EnumerateObject().Select(static property => property.Name));
        Assert.Equal("shared", level.GetProperty("name").GetString());
        Assert.Equal(260, level.GetProperty("version").GetInt32());
        Assert.True(level.GetProperty("complete").GetBoolean());
        Assert.True(level.GetProperty("hasWalkGrid").GetBoolean());
        var objects = level.GetProperty("objects").EnumerateArray().ToArray();
        Assert.Equal([40, 712, 1015], objects.Select(static item => item.GetProperty("offset").GetInt32()));
        Assert.Equal(["SPRT", "PART", "D3AI"], objects.Select(static item => item.GetProperty("code").GetString()));
        Assert.Equal(["offset", "code", "class", "name", "tail", "animCount", "properties"],
            objects[0].EnumerateObject().Select(static property => property.Name));
        Assert.Equal("café", objects[0].GetProperty("name").GetString());
        Assert.Equal("Café €", objects[0].GetProperty("properties").GetProperty("Caption").GetString());
        Assert.Equal("‘q’", objects[0].GetProperty("properties").GetProperty("caption").GetString());
        Assert.Equal(2, objects[2].GetProperty("animCount").GetInt32());

        using var second = JsonDocument.Parse(File.ReadAllText(Path.Combine(json, "area-b", "LEVELFILE", "shared.json")));
        Assert.False(second.RootElement.GetProperty("complete").GetBoolean());
        Assert.False(second.RootElement.GetProperty("hasWalkGrid").GetBoolean());
        Assert.Equal(1, second.RootElement.GetProperty("objects").GetArrayLength());
        var gridPath = Assert.Single(Directory.GetFiles(grid, "*.png", SearchOption.AllDirectories));
        Assert.Equal(Path.Combine(grid, "area-a", "Levelfile", "shared.png"), gridPath);
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, File.ReadAllBytes(gridPath)[..8]);
    }

    /// <summary>Direct binary inputs are sniffed regardless of extension and retain the original name with flat outputs.</summary>
    [Fact]
    public void DirectBinaryFileKeepsNameAndFlatDestination()
    {
        using var directory = new ModelExportTestDirectory();
        var input = Write(directory.Root, Path.Combine("source", "level[one].bin"), Gen4StreamFixture.MixedLevel(false));
        var output = Path.Combine(directory.Root, "output");
        var grid = Path.Combine(directory.Root, "grid");

        var result = CaptureOutput(() => EntityCommand.Execute(
            input, null, output, grid, true, TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("level[one].bin 3 object(s)", result.Output);
        Assert.Contains("walk grid empty", result.Output);
        Assert.Equal(Path.Combine(output, "level[one].json"), Assert.Single(Directory.GetFiles(output)));
        Assert.False(Directory.Exists(grid));
        using var decoded = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "level[one].json")));
        Assert.Equal("level[one].bin", decoded.RootElement.GetProperty("name").GetString());
        using var reopened = new FileStream(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(reopened.CanWrite);
    }

    /// <summary>Unrecognized binaries remain successful skips, missing paths fail, and canceled commands publish nothing.</summary>
    [Fact]
    public void SkippedMissingAndCanceledInputsRetainTheirEstablishedOutcomes()
    {
        using var directory = new ModelExportTestDirectory();
        var input = Write(directory.Root, "unrecognized.bin", "not a level"u8.ToArray());
        var output = Path.Combine(directory.Root, "output");
        var skipped = CaptureOutput(() => EntityCommand.Execute(
            input, output, output, output, false, TestContext.Current.CancellationToken));
        Assert.Equal(0, skipped.ExitCode);
        Assert.Empty(skipped.Output);
        var missing = CaptureOutput(() => EntityCommand.Execute(
            Path.Combine(directory.Root, "missing"), output, output, output, false, TestContext.Current.CancellationToken));
        Assert.Equal(1, missing.ExitCode);
        Assert.Contains("Error: Not found:", missing.Output);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        canceled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => EntityCommand.Execute(
            input, output, output, output, false, canceled.Token));
        Assert.False(Directory.Exists(output));
    }

    /// <summary>A denied binary source is reported as an input failure without creating export destinations.</summary>
    [Fact]
    public void UnavailableBinaryReturnsFailureWithoutPublishing()
    {
        using var directory = new ModelExportTestDirectory();
        var input = Write(directory.Root, "locked", Gen4StreamFixture.MixedLevel());
        var output = Path.Combine(directory.Root, "output");
        using var locked = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.None);

        var result = CaptureOutput(() => EntityCommand.Execute(
            input, output, output, output, true, TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Error:", result.Output);
        Assert.False(Directory.Exists(output));
    }

    /// <summary>Writes an independent fixture under the existing test-owned temporary-directory lifetime.</summary>
    /// <param name="root">The test-owned source directory.</param>
    /// <param name="relative">The source occurrence path below that directory.</param>
    /// <param name="bytes">The independently encoded binary payload.</param>
    /// <returns>The original source path used by the command.</returns>
    private static string Write(string root, string relative, byte[] bytes)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>Captures plain command output while restoring the process console even when execution fails.</summary>
    /// <param name="execute">The real command invocation to observe.</param>
    /// <returns>The command exit code and rendered text.</returns>
    private static (int ExitCode, string Output) CaptureOutput(Func<int> execute)
    {
        var previous = AnsiConsole.Console;
        using var writer = new StringWriter();
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(writer),
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors
        });
        AnsiConsole.Console.Profile.Width = 512;
        try { return (execute(), writer.ToString()); }
        finally { AnsiConsole.Console = previous; }
    }
}
