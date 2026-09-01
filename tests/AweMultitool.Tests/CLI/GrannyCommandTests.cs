using System.CommandLine;
using AweMultitool.CLI;
using Spectre.Console;
using Xunit;

namespace AweMultitool.Tests.CLI;

[CollectionDefinition("Granny command console", DisableParallelization = true)]
public sealed class GrannyCommandConsoleScope
{
    private GrannyCommandConsoleScope()
    {
    }

    public const string Name = "Granny command console";
}

[Collection(GrannyCommandConsoleScope.Name)]
public sealed class GrannyCommandTests(TestPaths paths)
{
    [Fact]
    public void ExplicitAnimationOptionTakesAPathWhileAnimateRemainsABooleanSwitch()
    {
        var command = GrannyCommand.Create();
        var animateOption = command.Options.OfType<Option<bool>>().Single(option =>
            option.Name == "--animate" ||
            option.Aliases.Contains("--animate", StringComparer.Ordinal));
        var animationOption = command.Options.OfType<Option<string?>>().Single(option =>
            option.Name == "--animation" ||
            option.Aliases.Contains("--animation", StringComparer.Ordinal));

        var granny2 = command.Parse(["model.GR2", "--animation", "idle.GR2"]);
        Assert.Empty(granny2.Errors);
        Assert.Equal("idle.GR2", granny2.GetValue(animationOption));
        Assert.False(granny2.GetValue(animateOption));

        var granny1 = command.Parse(["model.grn", "-a"]);
        Assert.Empty(granny1.Errors);
        Assert.True(granny1.GetValue(animateOption));
        Assert.Null(granny1.GetValue(animationOption));

        Assert.NotEmpty(command.Parse(["model.GR2", "--animation"]).Errors);
    }

    [Fact]
    public void DirectoryInputFindsBothGrannyGenerationsCaseInsensitively()
    {
        var root = Path.Combine(Path.GetTempPath(), $"awe-granny-command-{Guid.NewGuid():N}");
        var nested = Path.Combine(root, "nested");
        Directory.CreateDirectory(nested);

        try
        {
            var granny1 = Path.Combine(root, "first.GRN");
            var granny2 = Path.Combine(nested, "second.Gr2");
            File.WriteAllBytes(granny1, []);
            File.WriteAllBytes(granny2, []);
            File.WriteAllBytes(Path.Combine(root, "ignored.txt"), []);

            var files = GrannyCommand.Inputs(root);

            var expected = new[] { granny1, granny2 };
            Array.Sort(expected, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(expected, files);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SingleFileInputIsKeptForParserSniffing()
    {
        var input = Path.Combine("somewhere", "model.without-a-standard-extension");

        Assert.Equal([input], GrannyCommand.Inputs(input));
    }

    [Fact]
    public void ExplicitAnimationRejectsDirectoryAndGranny1InputsBeforeParsing()
    {
        var root = TempDirectory();
        try
        {
            var granny1 = Path.Combine(root, "model.grn");
            var animation = Path.Combine(root, "idle.gr2");
            File.WriteAllBytes(granny1, []);
            File.WriteAllBytes(animation, []);

            Assert.Equal(1, GrannyCommand.Execute(
                root, output: null, animate: false, animationPath: animation, verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(1, GrannyCommand.Execute(
                granny1, output: null, animate: false, animationPath: animation, verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ExplicitAnimationRequiresAnExistingGranny2Source()
    {
        var root = TempDirectory();
        try
        {
            var model = Path.Combine(root, "model.gr2");
            var wrongExtension = Path.Combine(root, "idle.grn");
            var invalidGranny2 = Path.Combine(root, "idle.gr2");
            File.WriteAllBytes(model, []);
            File.WriteAllBytes(wrongExtension, []);
            File.WriteAllBytes(invalidGranny2, []);

            Assert.Equal(1, GrannyCommand.Execute(
                model, output: null, animate: false,
                animationPath: Path.Combine(root, "missing.gr2"), verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(1, GrannyCommand.Execute(
                model, output: null, animate: false, animationPath: wrongExtension, verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(1, GrannyCommand.Execute(
                model, output: null, animate: false, animationPath: invalidGranny2, verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Granny1AndGranny2AnimationSwitchesAreMutuallyExclusive()
    {
        var root = TempDirectory();
        try
        {
            var model = Path.Combine(root, "model.gr2");
            File.WriteAllBytes(model, []);

            Assert.Equal(1, GrannyCommand.Execute(
                model, output: null, animate: true,
                animationPath: Path.Combine(root, "idle.gr2"), verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [CorpusFact]
    public void ExplicitGranny2AnimationExportsTheChosenCrossFileClip()
    {
        var build = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(build is not null, "Lights Camera Pants is not staged.");
        var model = build.File("Models/biologist/biologist_model.GR2");
        var animation = build.File("Models/biologist/biologist_idle1.GR2");
        Assert.SkipUnless(model is not null && animation is not null,
            "The biologist model/idle fixtures are not staged.");

        var output = TempDirectory();
        try
        {
            Assert.Equal(0, GrannyCommand.Execute(
                model, output, animate: false, animationPath: animation, verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));

            var glbPath = Path.Combine(output, "biologist_model.glb");
            Assert.True(File.Exists(glbPath));
            SkinnedGlbAssert.IsSkinned(
                File.ReadAllBytes(glbPath),
                "biologist_model",
                minNodes: 73,
                expectedJoints: 33,
                expectAnimation: true);
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [CorpusFact]
    public void ExplicitScaleShearOnlyAnimationIsAcceptedAndExported()
    {
        var build = paths.Build(AweGame.ScoobyDoo2);
        Assert.SkipUnless(build is not null, "Scooby-Doo 2 is not staged.");
        var model = build.File("Models/Items/Panel/chipblack_model.GR2");
        Assert.SkipUnless(model is not null, "The chipblack model fixture is not staged.");

        var output = TempDirectory();
        try
        {
            var result = CaptureOutput(() => GrannyCommand.Execute(
                model,
                output,
                animate: false,
                animationPath: model,
                verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal(0, result.ExitCode);
            Assert.DoesNotContain("has no channels matching", result.Output);
            Assert.True(File.Exists(Path.Combine(output, "chipblack_model.glb")));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [CorpusFact]
    public void ExplicitGranny2AnimationWithoutMatchingChannelsFails()
    {
        var scooby = paths.Build(AweGame.ScoobyDoo2);
        var lcp = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(scooby is not null && lcp is not null,
            "Scooby-Doo 2 and Lights Camera Pants are not staged.");
        var model = scooby.File("Models/Items/snack_model.GR2");
        var animation = lcp.File("Models/biologist/biologist_idle1.GR2");
        Assert.SkipUnless(model is not null && animation is not null,
            "The snack model and biologist idle fixtures are not staged.");

        Assert.Equal(1, GrannyCommand.Execute(
            model,
            output: null,
            animate: false,
            animationPath: animation,
            verbose: false,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    [CorpusFact]
    public void ExplicitMalformedAnimationFailsInSourcePreflightWithoutWritingOutput()
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipUnless(build is not null, "Battle for Bikini Bottom is not staged.");
        var model = build.File("Models/People/Patbowling/patbowling_model.GR2");
        var animation = build.File("Models/People/Patbowling/patbowling_Idlet1.GR2");
        Assert.SkipUnless(model is not null && animation is not null,
            "The Patbowling model and idle fixtures are not staged.");

        var output = TempDirectory();
        try
        {
            var result = CaptureOutput(() => GrannyCommand.Execute(
                model,
                output,
                animate: false,
                animationPath: animation,
                verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal(1, result.ExitCode);
            Assert.Contains("patbowling_Idlet1.GR2: clip[", result.Output);
            Assert.Contains("/group[", result.Output);
            Assert.Contains("/track[", result.Output);
            Assert.Contains("'Dummy03'", result.Output);
            Assert.Contains("/PositionCurve.Knots", result.Output);
            Assert.Contains("has 119 elements but no data", result.Output);
            Assert.DoesNotContain("patbowling_model.GR2:", result.Output);
            Assert.DoesNotContain("model(s)", result.Output);
            Assert.Empty(Directory.EnumerateFileSystemEntries(output));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [CorpusFact]
    public void ExplicitSourceWithoutAnimationClipsFailsDistinctlyWithoutWritingOutput()
    {
        var build = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(build is not null, "Lights Camera Pants is not staged.");
        var model = build.File("Models/biologist/biologist_model.GR2");
        Assert.SkipUnless(model is not null, "The biologist model fixture is not staged.");

        var output = TempDirectory();
        try
        {
            var result = CaptureOutput(() => GrannyCommand.Execute(
                model,
                output,
                animate: false,
                animationPath: model,
                verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal(1, result.ExitCode);
            Assert.Contains(
                "biologist_model.GR2: does not contain any Granny 2 animation clips.",
                result.Output);
            Assert.DoesNotContain("model(s)", result.Output);
            Assert.Empty(Directory.EnumerateFileSystemEntries(output));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    private static CommandResult CaptureOutput(Func<int> execute)
    {
        var previous = AnsiConsole.Console;
        using var writer = new StringWriter();
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(writer),
        });

        try
        {
            return new CommandResult(execute(), writer.ToString());
        }
        finally
        {
            AnsiConsole.Console = previous;
        }
    }

    private static string TempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"awe-granny-command-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed record CommandResult(int ExitCode, string Output);
}
