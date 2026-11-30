using AweMultitool.CLI;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Tests.Core.Operations;
using Spectre.Console;

namespace AweMultitool.Tests.CLI;

/// <summary>Exercises explicit Granny 1 model/clip commands through the existing loader and export operation.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class GrannyExternalAnimationCommandTests(TestPaths paths)
{
    /// <summary>The registered Jimmy body/idle pair retains skinning, animation and ordinary texture output.</summary>
    [CorpusFact]
    public void ExplicitGranny1AnimationExportsTheSelectedClipAndTextures()
    {
        var build = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipUnless(build is not null, "Jimmy vs Negatron is not staged.");
        var model = build.File("grn/jimmybase.grn");
        var animation = build.File("grn/jimmyidle.grn");
        Assert.SkipUnless(model is not null && animation is not null, "The Jimmy body/idle pair is unavailable.");
        var temporary = TempDirectory();
        var root = temporary.Root;
        try
        {
            var output = Path.Combine(root, "models");
            var textures = Path.Combine(root, "textures");
            var result = CaptureOutput(() => GrannyCommand.Execute(model, output, textures, false,
                animation, false, TestContext.Current.CancellationToken));

            Assert.True(result.ExitCode == 0, result.Output);
            var glbPath = Path.Combine(output, Path.GetFileNameWithoutExtension(model) + ".glb");
            Assert.True(File.Exists(glbPath));
            var glb = File.ReadAllBytes(glbPath);
            GlbAssert.IsValid(glb, "Jimmy explicit idle");
            SkinnedGlbAssert.IsSkinned(glb, "Jimmy explicit idle", 36, 35, true);
            var summary = string.Join(' ', result.Output.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            Assert.Contains("1 model(s)", summary);
            Assert.Contains("1 animated", summary);
            Assert.Contains("698 triangle(s)", summary);
            Assert.Contains("1 exported", summary);
            var textureFiles = Directory.GetFiles(textures, "*.png", SearchOption.AllDirectories);
            Assert.NotEmpty(textureFiles);
            Assert.Contains($"{textureFiles.Length} texture(s) exported", summary);
            Assert.All(textureFiles, path => Assert.True(ImageWriter.IsPng(File.ReadAllBytes(path))));
        }
        finally { temporary.Dispose(); }
    }

    /// <summary>Absent explicit clips fail before model parsing or output creation.</summary>
    [Fact]
    public void MissingGranny1ClipFailsWithoutWritingOutput()
    {
        var temporary = TempDirectory();
        var root = temporary.Root;
        try
        {
            var model = Path.Combine(root, "model.grn");
            File.WriteAllBytes(model, []);
            var output = Path.Combine(root, "output");
            var result = CaptureOutput(() => GrannyCommand.Execute(model, output, false,
                Path.Combine(root, "missing.grn"), false, TestContext.Current.CancellationToken));

            Assert.Equal(1, result.ExitCode);
            Assert.Contains("Animation not found:", result.Output);
            Assert.Contains("missing.grn", result.Output);
            Assert.False(Directory.Exists(output));
        }
        finally { temporary.Dispose(); }
    }

    /// <summary>A well-formed body without tracks is distinct from a usable separately selected clip.</summary>
    [CorpusFact]
    public void Granny1SourceWithoutAnimationFailsWithoutWritingOutput()
    {
        var build = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipUnless(build is not null, "Jimmy vs Negatron is not staged.");
        var model = build.File("grn/jimmybase.grn");
        Assert.SkipUnless(model is not null, "The Jimmy body fixture is unavailable.");
        var temporary = TempDirectory();
        var root = temporary.Root;
        try
        {
            var output = Path.Combine(root, "output");
            var result = CaptureOutput(() => GrannyCommand.Execute(model, output, false, model, false,
                TestContext.Current.CancellationToken));

            Assert.Equal(1, result.ExitCode);
            Assert.Contains("jimmybase.grn", result.Output, StringComparison.OrdinalIgnoreCase);
            Assert.False(Directory.Exists(output));
        }
        finally { temporary.Dispose(); }
    }

    /// <summary>Malformed explicit clip payloads are reported instead of falling back to a static body.</summary>
    [CorpusFact]
    public void MalformedGranny1ClipFailsWithoutWritingOutput()
    {
        var build = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipUnless(build is not null, "Jimmy vs Negatron is not staged.");
        var model = build.File("grn/jimmybase.grn");
        Assert.SkipUnless(model is not null, "The Jimmy body fixture is unavailable.");
        var temporary = TempDirectory();
        var root = temporary.Root;
        try
        {
            var animation = Path.Combine(root, "malformed.grn");
            File.WriteAllBytes(animation, [1, 2, 3]);
            var output = Path.Combine(root, "output");
            var result = CaptureOutput(() => GrannyCommand.Execute(model, output, false, animation, false,
                TestContext.Current.CancellationToken));

            Assert.Equal(1, result.ExitCode);
            Assert.Contains("malformed.grn", result.Output);
            Assert.False(Directory.Exists(output));
        }
        finally { temporary.Dispose(); }
    }

    /// <summary>Captures the actual command's existing human-readable output while preserving the process console.</summary>
    /// <param name="execute">The command invocation.</param>
    /// <returns>The exit code and rendered text.</returns>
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
        try { return (execute(), writer.ToString()); }
        finally { AnsiConsole.Console = previous; }
    }

    /// <summary>Creates a unique disposable directory for this command's outputs.</summary>
    /// <returns>The existing validated temporary-directory owner.</returns>
    private static ModelExportTestDirectory TempDirectory()
    {
        var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        return directory;
    }
}
