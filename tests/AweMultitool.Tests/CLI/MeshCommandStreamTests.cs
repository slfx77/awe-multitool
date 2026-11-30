using System.CommandLine;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Core.Formats.Mesh;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Spectre.Console;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks actual bounded OMT mesh exports, stable split names and successful output retention after parser failure.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class MeshCommandStreamTests
{
    private static readonly string[] SplitOutputNames = ["repeated_1.glb", "repeated_2.glb"];
    private static readonly string[] MergedOutputNames = ["fixture.glb"];

    /// <summary>The opt-in command flag reaches composed-scene export while default parsing remains static.</summary>
    [Fact]
    public void PreserveSceneFlagPublishesSourceCompositionThroughTheCommand()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var input = Path.Combine(directory.Root, "fixture.omt");
        var output = Path.Combine(directory.Root, "export");
        File.WriteAllBytes(input, OmtNativePreviewAdmissionTests.Container([]));
        var command = MeshCommand.Create();
        var option = command.Options.OfType<Option<bool>>().Single(item => item.Name == "--preserve-scene");
        Assert.False(command.Parse([input]).GetValue(option));
        Assert.True(command.Parse([input, "--preserve-scene"]).GetValue(option));

        var result = Invoke([input, "--output", output, "--preserve-scene", "--no-entities"]);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Exported 1 model(s), 2 triangles", result.Output);
        var file = Assert.Single(Directory.GetFiles(output, "*.glb"));
        Assert.Equal("fixture.glb", Path.GetFileName(file));
        var graph = ModelRoot.Load(file);
        Assert.Equal(2, graph.LogicalMeshes.SelectMany(static mesh => mesh.Primitives)
            .Sum(static primitive => primitive.GetTriangleIndices().Count()));
        var placements = graph.Extras!["multitoolComposition"]!["placements"]!.AsArray();
        Assert.Equal("terrain", Assert.Single(placements)!["identity"]!.GetValue<string>());
        using var exclusive = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    /// <summary>Conflicting output modes fail before source lookup or creating any output directory.</summary>
    [Fact]
    public void PreserveSceneRejectsSplitBeforeOutputCreation()
    {
        using var directory = new ModelExportTestDirectory();
        var result = Invoke([Path.Combine(directory.Root, "missing.omt"), "--output",
            Path.Combine(directory.Root, "export"), "--preserve-scene", "--split"]);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("--preserve-scene cannot be combined with --split", result.Output);
        Assert.DoesNotContain("Not found", result.Output);
        Assert.False(Directory.Exists(directory.Root));
    }
    /// <summary>Merged and split exports retain visible geometry, source names and suppression of collision-only shapes.</summary>
    /// <param name="split">Whether each shape receives its existing separate output file.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExportsRetainGeometryAndOutputNames(bool split)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var input = Path.Combine(directory.Root, "fixture.omt");
        var output = Path.Combine(directory.Root, "export");
        File.WriteAllBytes(input, OmtNativePreviewAdmissionTests.Container([]));

        var result = Execute(input, output, split, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(split ? "Exported 2 model(s), 2 triangles" : "Exported 1 model(s), 2 triangles", result.Output);
        var files = Directory.GetFiles(output, "*.glb", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(split ? SplitOutputNames : MergedOutputNames,
            files.Select(Path.GetFileName));
        var triangles = 0;
        foreach (var file in files)
        {
            var model = ModelRoot.Load(file);
            foreach (var primitive in model.LogicalMeshes.SelectMany(static mesh => mesh.Primitives))
            {
                triangles += primitive.GetTriangleIndices().Count();
                Assert.Equal(3, primitive.GetVertexAccessor("POSITION").Count);
                Assert.Equal(new System.Numerics.Vector3(1, 2, -6),
                    primitive.GetVertexAccessor("POSITION").AsVector3Array()[0]);
            }
        }
        Assert.Equal(2, triangles);
        using var exclusive = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    /// <summary>A later invalid shape returns the original failure code while retaining the successful earlier split output.</summary>
    [Fact]
    public void LaterShapeFailurePreservesSuccessfulExportAndReleasesSource()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var input = Path.Combine(directory.Root, "fixture.omt");
        var output = Path.Combine(directory.Root, "export");
        var bytes = OmtNativePreviewAdmissionTests.Container([]);
        var invalid = OmtFile.GetFileList(bytes).Single(static entry => entry.Directory == OmtFile.ShapeType && entry.Id == 2);
        bytes[(int)invalid.Offset] = 0;
        File.WriteAllBytes(input, bytes);

        var result = Execute(input, output, true, TestContext.Current.CancellationToken);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Exported 1 model(s), 1 triangles, 1 failed", result.Output);
        var successful = Assert.Single(Directory.GetFiles(output, "*.glb", SearchOption.AllDirectories));
        Assert.Equal("repeated_1.glb", Path.GetFileName(successful));
        Assert.Single(Assert.Single(Assert.Single(ModelRoot.Load(successful).LogicalMeshes).Primitives).GetTriangleIndices());
        using var exclusive = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    /// <summary>Pre-cancellation leaves an absent source and output untouched and preserves the caller's token.</summary>
    [Fact]
    public void CancellationPrecedesSourceLookupAndOutputCreation()
    {
        using var directory = new ModelExportTestDirectory();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var error = Assert.ThrowsAny<OperationCanceledException>(() => Execute(
            Path.Combine(directory.Root, "missing.omt"), Path.Combine(directory.Root, "export"), false, canceled.Token));
        Assert.Equal(canceled.Token, error.CancellationToken);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Runs the real command with portable export options and restores its process-wide console after every outcome.</summary>
    /// <param name="input">The one authored OMT source.</param>
    /// <param name="output">The test-owned output directory.</param>
    /// <param name="split">The existing split-output option.</param>
    /// <param name="cancellationToken">The caller's operation token.</param>
    /// <returns>The original command exit code and plain rendered output.</returns>
    private static (int ExitCode, string Output) Execute(string input, string output, bool split,
        CancellationToken cancellationToken)
    {
        var previous = AnsiConsole.Console;
        using var writer = new StringWriter();
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(writer),
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors
        });
        try
        {
            var exitCode = MeshCommand.Execute(input, output, split, false, false, false, null, true, cancellationToken);
            return (exitCode, writer.ToString());
        }
        finally { AnsiConsole.Console = previous; }
    }

    /// <summary>Invokes the actual parser-bound action and captures its unchanged process-console reporting.</summary>
    /// <param name="arguments">The complete mesh command arguments without its command name.</param>
    /// <returns>The action's exit code and plain console output.</returns>
    private static (int ExitCode, string Output) Invoke(string[] arguments)
    {
        var previous = AnsiConsole.Console;
        using var writer = new StringWriter();
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(writer),
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors
        });
        try
        {
            var parsed = MeshCommand.Create().Parse(arguments);
            Assert.Empty(parsed.Errors);
            return (parsed.Invoke(), writer.ToString());
        }
        finally { AnsiConsole.Console = previous; }
    }
}
