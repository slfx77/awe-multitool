using System.CommandLine;
using AweMultitool.CLI;
using AweMultitool.Core.BinaryIO;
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
        var texturesOption = command.Options.OfType<Option<string?>>().Single(option =>
            option.Name == "--textures" ||
            option.Aliases.Contains("--textures", StringComparer.Ordinal));

        var granny2 = command.Parse(["model.GR2", "--animation", "idle.GR2"]);
        Assert.Empty(granny2.Errors);
        Assert.Equal("idle.GR2", granny2.GetValue(animationOption));
        Assert.False(granny2.GetValue(animateOption));

        var textures = command.Parse(["model.GR2", "--textures", "png"]);
        Assert.Empty(textures.Errors);
        Assert.Equal("png", textures.GetValue(texturesOption));

        var granny1 = command.Parse(["model.grn", "-a"]);
        Assert.Empty(granny1.Errors);
        Assert.True(granny1.GetValue(animateOption));
        Assert.Null(granny1.GetValue(animationOption));

        Assert.NotEmpty(command.Parse(["model.GR2", "--animation"]).Errors);
        Assert.NotEmpty(command.Parse(["model.GR2", "--textures"]).Errors);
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

    [CorpusFact]
    public void DirectoryExportPreservesParentsForDuplicateModelStems()
    {
        var build = paths.Build(AweGame.ScoobyDoo2);
        Assert.SkipUnless(build is not null, "Scooby-Doo 2 is not staged.");
        var outfit = build.File("Models/Items/Outfit/top01_model.GR2");
        var pieces = build.File("Models/Items/Pieces/top01_model.GR2");
        Assert.SkipUnless(outfit is not null && pieces is not null,
            "The duplicate-stem top01 fixtures are not staged.");

        var root = TempDirectory();
        var input = Path.Combine(root, "input");
        var output = Path.Combine(root, "output");
        var inputOutfit = Path.Combine(input, "Models", "Items", "Outfit", "top01_model.GR2");
        var inputPieces = Path.Combine(input, "Models", "Items", "Pieces", "top01_model.GR2");
        Directory.CreateDirectory(Path.GetDirectoryName(inputOutfit)!);
        Directory.CreateDirectory(Path.GetDirectoryName(inputPieces)!);
        File.Copy(outfit!, inputOutfit);
        File.Copy(pieces!, inputPieces);

        try
        {
            var result = CaptureOutput(() => GrannyCommand.Execute(
                input, output, verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));

            Assert.True(result.ExitCode == 0, result.Output);
            var outfitGlb = Path.Combine(
                output, "Models", "Items", "Outfit", "top01_model.glb");
            var piecesGlb = Path.Combine(
                output, "Models", "Items", "Pieces", "top01_model.glb");
            Assert.True(File.Exists(outfitGlb));
            Assert.True(File.Exists(piecesGlb));
            GlbAssert.IsValid(File.ReadAllBytes(outfitGlb), "Outfit/top01_model");
            GlbAssert.IsValid(File.ReadAllBytes(piecesGlb), "Pieces/top01_model");
            Assert.Equal(2, Directory.GetFiles(output, "*.glb", SearchOption.AllDirectories).Length);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [CorpusFact]
    public void SameParentCrossGenerationSourcesShareOneDisambiguatedExportIdentity()
    {
        var employee = paths.Build(AweGame.EmployeeOfTheMonth);
        var lcp = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(employee is not null && lcp is not null,
            "Employee of the Month and Lights Camera Pants are not staged.");
        var granny1 = employee.File("models/items/ikp6_model.grn");
        var granny2 = lcp.File("scenes/L00_Minigames/Javver/models/trashcan_model.GR2");
        Assert.SkipUnless(granny1 is not null && granny2 is not null,
            "The open-texture Granny 1 and Granny 2 fixtures are not staged.");

        var root = TempDirectory();
        var input = Path.Combine(root, "input");
        var output = Path.Combine(root, "output");
        var textures = Path.Combine(root, "textures");
        Directory.CreateDirectory(input);
        File.Copy(granny1!, Path.Combine(input, "shared.grn"));
        File.Copy(granny2!, Path.Combine(input, "shared.gr2"));

        try
        {
            var result = CaptureOutput(() => GrannyCommand.Execute(
                input,
                output,
                textureOutput: textures,
                animate: false,
                animationPath: null,
                verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));

            Assert.True(result.ExitCode == 0, result.Output);
            var granny2Glb = Path.Combine(output, "shared.glb");
            var granny1Glb = Path.Combine(output, "shared-grn.glb");
            Assert.True(File.Exists(granny2Glb));
            Assert.True(File.Exists(granny1Glb));
            GlbAssert.IsValid(File.ReadAllBytes(granny2Glb), "shared GR2");
            GlbAssert.IsValid(File.ReadAllBytes(granny1Glb), "shared GRN");

            Assert.True(File.Exists(Path.Combine(
                textures, "shared", "1-barreloNuts.png")));
            Assert.True(File.Exists(Path.Combine(
                textures, "shared-grn", "1-condoms.png")));
            Assert.Equal(4, Directory.GetFiles(
                textures, "*.png", SearchOption.AllDirectories).Length);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [CorpusFact]
    public void ManagedGranny2TextureExportsUnderModelIdentityWithoutArtistDirectories()
    {
        var build = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(build is not null, "Lights Camera Pants is not staged.");
        var model = build.File("scenes/L00_Minigames/Javver/models/trashcan_model.GR2");
        Assert.SkipUnless(model is not null, "The managed DXT3 trashcan fixture is not staged.");

        var root = TempDirectory();
        var input = Path.Combine(root, "input");
        var textures = Path.Combine(root, "textures");
        var copiedModel = Path.Combine(
            input, "scenes", "L00_Minigames", "Javver", "models", "trashcan_model.GR2");
        Directory.CreateDirectory(Path.GetDirectoryName(copiedModel)!);
        File.Copy(model!, copiedModel);
        try
        {
            var result = CaptureOutput(() => GrannyCommand.Execute(
                input,
                output: null,
                textureOutput: textures,
                animate: false,
                animationPath: null,
                verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));

            Assert.True(result.ExitCode == 0, result.Output);
            var expected = Path.Combine(
                textures,
                "scenes", "L00_Minigames", "Javver", "models", "trashcan_model",
                "1-barreloNuts.png");
            Assert.True(File.Exists(expected));
            Assert.True(ImageWriter.IsPng(File.ReadAllBytes(expected)));
            Assert.Equal(
                [expected],
                Directory.GetFiles(textures, "*.png", SearchOption.AllDirectories));
            var summary = CompactOutput(result.Output);
            Assert.Contains("1 texture(s) exported", summary);
            Assert.Contains("0 proprietary Bink skipped", summary);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [CorpusFact]
    public void ProprietaryGranny2BinkIsCountedAndSkippedWithoutFailure()
    {
        var build = paths.Build(AweGame.ScoobyDoo2);
        Assert.SkipUnless(build is not null, "Scooby-Doo 2 is not staged.");
        var model = build.File("Models/Items/snack_model.GR2");
        Assert.SkipUnless(model is not null, "The Bink snack fixture is not staged.");

        var root = TempDirectory();
        var textures = Path.Combine(root, "textures");
        try
        {
            var result = CaptureOutput(() => GrannyCommand.Execute(
                model!,
                output: null,
                textureOutput: textures,
                animate: false,
                animationPath: null,
                verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));

            Assert.True(result.ExitCode == 0, result.Output);
            Assert.Empty(Directory.Exists(textures)
                ? Directory.GetFiles(textures, "*.png", SearchOption.AllDirectories)
                : []);
            var summary = CompactOutput(result.Output);
            Assert.Contains("0 texture(s) exported", summary);
            Assert.Contains("1 proprietary Bink skipped", summary);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [CorpusFact]
    public void Granny1DocumentTexturesExportAsOrdinalPngs()
    {
        var build = paths.Build(AweGame.EmployeeOfTheMonth);
        Assert.SkipUnless(build is not null, "Employee of the Month is not staged.");
        var model = build.File("models/items/ikp6_model.grn");
        Assert.SkipUnless(model is not null, "The internally textured ikp6 fixture is not staged.");

        var root = TempDirectory();
        var textures = Path.Combine(root, "textures");
        try
        {
            var result = CaptureOutput(() => GrannyCommand.Execute(
                model!,
                output: null,
                textureOutput: textures,
                animate: false,
                animationPath: null,
                verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));

            Assert.True(result.ExitCode == 0, result.Output);
            var expected = new[]
            {
                Path.Combine(textures, "ikp6_model", "1-condoms.png"),
                Path.Combine(textures, "ikp6_model", "2-patty.png"),
                Path.Combine(textures, "ikp6_model", "3-plate.png"),
            };
            Assert.Equal(expected, Directory.GetFiles(
                textures, "*.png", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
            Assert.All(expected, path => Assert.True(ImageWriter.IsPng(File.ReadAllBytes(path))));
            var summary = CompactOutput(result.Output);
            Assert.Contains("3 texture(s) exported", summary);
            Assert.Contains("0 proprietary Bink skipped", summary);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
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
    public void Granny1AnimateSwitchIsRejectedForGranny2Models()
    {
        var build = paths.Build(AweGame.ScoobyDoo2);
        Assert.SkipUnless(build is not null, "Scooby-Doo 2 is not staged.");
        var model = build.File("Models/Items/snack_model.GR2");
        Assert.SkipUnless(model is not null, "The Granny 2 snack model is not staged.");

        var result = CaptureOutput(() => GrannyCommand.Execute(
            model!, output: null, animate: true, animationPath: null, verbose: false,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Granny 1", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--animation", result.Output, StringComparison.Ordinal);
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
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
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

    private static string CompactOutput(string output) =>
        string.Join(' ', output.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string TempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"awe-granny-command-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed record CommandResult(int ExitCode, string Output);
}
