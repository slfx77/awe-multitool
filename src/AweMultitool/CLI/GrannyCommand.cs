using System.Globalization;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Reads Granny 1 and Granny 2 models and exports them as glTF.</summary>
public static class GrannyCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Creates the existing Granny inspection/conversion command and its explicit source options.</summary>
    /// <returns>A command whose processing delegates to the portable operation registry.</returns>
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = Strings.GetString("Cli.Granny.Input.Description")
        };
        var outputOption = new Option<string?>("-o", "--output")
        {
            Description = Strings.GetString("Cli.Granny.Output.Description")
        };
        var texturesOption = new Option<string?>("--textures")
        {
            Description =
                Strings.GetString("Cli.Granny.Textures.Description")
        };
        var animateOption = new Option<bool>("-a", "--animate")
        {
            Description = Strings.GetString("Cli.Granny.Animate.Description")
        };
        var animationOption = new Option<string?>("--animation")
        {
            Description = Strings.GetString("Cli.Granny.Animation.Description")
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = Strings.GetString("Cli.Granny.Verbose.Description")
        };

        var command = new Command(
            "granny",
            Strings.GetString("Cli.Granny.Description"));
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(texturesOption);
        command.Options.Add(animateOption);
        command.Options.Add(animationOption);
        command.Options.Add(verboseOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(outputOption),
            parseResult.GetValue(texturesOption),
            parseResult.GetValue(animateOption),
            parseResult.GetValue(animationOption),
            parseResult.GetValue(verboseOption),
            cancellationToken)));

        return command;
    }

    /// <summary>Runs static model inspection or export with the established default texture policy.</summary>
    internal static int Execute(string input, string? output, bool verbose,
        CancellationToken cancellationToken = default)
    {
        return Execute(input, output, null, false, null, verbose, cancellationToken);
    }

    /// <summary>Runs inspection or export with an optional self-contained Granny 1 clip.</summary>
    internal static int Execute(
        string input, string? output, bool animate, bool verbose,
        CancellationToken cancellationToken = default)
    {
        return Execute(input, output, null, animate, null, verbose, cancellationToken);
    }

    /// <summary>Runs inspection or export with one explicit animation source and no separate texture directory.</summary>
    internal static int Execute(
        string input,
        string? output,
        bool animate,
        string? animationPath,
        bool verbose,
        CancellationToken cancellationToken = default)
    {
        return Execute(input, output, null, animate, animationPath, verbose, cancellationToken);
    }

    /// <summary>Validates command options and presents ordered portable preparation and export results.</summary>
    /// <param name="input">The original single source or recursively enumerated directory.</param>
    /// <param name="output">Optional model-output root, using the existing source-relative layout.</param>
    /// <param name="textureOutput">Optional texture-output root; GR2 textures precede model construction.</param>
    /// <param name="animate">Includes a self-contained Granny 1 clip when one exists.</param>
    /// <param name="animationPath">One explicit same-generation animation, requiring a single model source.</param>
    /// <param name="verbose">Whether to print each model and committed texture.</param>
    /// <param name="cancellationToken">Cancels reads and output without converting cancellation into a failed-model count.</param>
    /// <returns>Zero when all source jobs succeed, or one for invalid options or any failed source.</returns>
    internal static int Execute(
        string input,
        string? output,
        string? textureOutput,
        bool animate,
        string? animationPath,
        bool verbose,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Directory.Exists(input) && !File.Exists(input))
        {
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Granny.ErrorNotFound"), Markup.Escape(input)));
            return 1;
        }

        Gr2TypeTree? animationTree = null;
        var externalGranny1Animation = false;
        if (animationPath is not null)
        {
            if (animate)
            {
                AnsiConsole.MarkupLine(
                    Strings.GetString("Cli.Granny.ErrorAnimateAndAnimationCannotBeUsed"));
                return 1;
            }

            if (Directory.Exists(input))
            {
                AnsiConsole.MarkupLine(
                    Strings.GetString("Cli.Granny.ErrorAnimationRequiresOneGrannyModelFile"));
                return 1;
            }

            externalGranny1Animation = Path.GetExtension(input).Equals(".grn", StringComparison.OrdinalIgnoreCase);
            if (!externalGranny1Animation && !Path.GetExtension(input).Equals(".gr2", StringComparison.OrdinalIgnoreCase))
            {
                AnsiConsole.MarkupLine(
                    Strings.GetString("Cli.Granny.ErrorAnimationCanOnlyBeAppliedTo"));
                return 1;
            }

            if (!File.Exists(animationPath))
            {
                AnsiConsole.MarkupLine(
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Granny.ErrorAnimationNotFound"), Markup.Escape(animationPath)));
                return 1;
            }

            if (!Path.GetExtension(animationPath).Equals(externalGranny1Animation ? ".grn" : ".gr2", StringComparison.OrdinalIgnoreCase))
            {
                AnsiConsole.MarkupLine(externalGranny1Animation
                    ? Strings.GetString("Cli.Granny.ErrorAnimationMustNameAGrannyGrn")
                    : Strings.GetString("Cli.Granny.ErrorAnimationMustNameAGrannyGr2"));
                return 1;
            }

            if (!externalGranny1Animation)
            {
                try
                {
                    animationTree = AweOperations.PrepareGrannyAnimationAsync(animationPath, cancellationToken)
                        .GetAwaiter().GetResult();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    var animationName = Path.GetFileName(animationPath);
                    var diagnostic = ex.Message.StartsWith(animationName + ":", StringComparison.Ordinal) ||
                        string.Equals(ex.Message, string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Granny.IsNotAGrannyFile"), animationName), StringComparison.Ordinal)
                        ? ex.Message
                        : $"{animationName}: {ex.Message}";
                    AnsiConsole.MarkupLine(
                        string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Granny.Error"), Markup.Escape(diagnostic)));
                    return 1;
                }
            }
        }

        var inputRoot = Directory.Exists(input) ? input : null;
        var plans = GrannyExportLayout.PlanSources(Inputs(input), inputRoot);
        var library = new GrannyTextureLibrary(InstallRootOf(input));
        var models = 0;
        var meshes = 0;
        var textured = 0;
        var animated = 0;
        var exported = 0;
        var triangles = 0;
        var failed = 0;
        var texturesExported = 0;
        var proprietaryBinkSkipped = 0;
        var unsupportedTexturesSkipped = 0;

        foreach (var plan in plans)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = plan.SourcePath;

            // One malformed model must not abort a whole-folder run, so every failure — a bad parse,
            // a build that throws, or an export the glTF layer rejects — is reported and skipped.
            try
            {
                var relativeSource = plan.RelativeSourcePath;
                var document = AweOperations.PrepareGrannyModelAsync(new GrannyModelPreparationRequest(
                    file, library, animate, animationPath, animationTree,
                    textureOutput is null ? null : items =>
                    {
                        var textureCounts = ExportTextures(items, textureOutput, relativeSource, verbose, cancellationToken);
                        texturesExported += textureCounts.Exported;
                        proprietaryBinkSkipped += textureCounts.ProprietaryBinkSkipped;
                        unsupportedTexturesSkipped += textureCounts.UnsupportedSkipped;
                    }), cancellationToken).GetAwaiter().GetResult();

                if (document is null)
                {
                    continue; // an animation-only file carries no mesh
                }

                models++;
                meshes += document.Meshes.Count;
                triangles += document.TriangleCount;
                if (document.Textures.Count > 0)
                {
                    textured++;
                }

                if (document.SkeletalAnimations.Count > 0)
                {
                    animated++;
                }

                if (verbose)
                {
                    var bones = document.Skins.Sum(skin => skin.JointNodeIndices.Length);
                    AnsiConsole.MarkupLine(
                        string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Granny.BoneSTriangleS"), Markup.Escape(document.Name), bones, document.TriangleCount));
                }

                if (output is not null)
                {
                    var target = GrannyExportLayout.ModelPath(output, relativeSource);
                    if (AweOperations.ExportModelAsync(new ModelExportRequest(
                            document, Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target)),
                            cancellationToken).GetAwaiter().GetResult().OutputPath is not null)
                    {
                        exported++;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var modelName = Path.GetFileName(file);
                var animationName = animationPath is null
                    ? null
                    : Path.GetFileName(animationPath);
                var diagnostic = ex.Message.StartsWith(
                                     modelName + ":", StringComparison.Ordinal) ||
                                 (animationName is not null && ex.Message.StartsWith(
                                     animationName + ":", StringComparison.Ordinal))
                    ? ex.Message
                    : $"{modelName}: {ex.Message}";
                AnsiConsole.MarkupLine(
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Granny.Error"), Markup.Escape(diagnostic)));
                failed++;
            }
        }

        var textureSummary = "";
        if (textureOutput is not null)
        {
            textureSummary = string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Granny.TextureSExportedProprietaryBinkSkipped"), texturesExported, proprietaryBinkSkipped);
            if (unsupportedTexturesSkipped > 0)
            {
                textureSummary +=
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Granny.UnsupportedSkipped"), unsupportedTexturesSkipped);
            }
        }

        AnsiConsole.MarkupLine(
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Granny.ModelSMeshEsTexturedTriangleS"), models, meshes, textured, (animate || animationPath is not null ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Granny.Animated"), animated) : ""), triangles, (output is not null ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Granny.Exported"), exported) : ""), textureSummary));
        return failed > 0 ? 1 : 0;
    }

    /// <summary>Exports decoded textures in source order while retaining unsupported-slot accounting and per-source failures.</summary>
    /// <param name="items">Original reflected ordinals or compact document ordinals, selected by the existing format path.</param>
    /// <param name="textureOutput">The explicit texture output root.</param>
    /// <param name="relativeSource">The original model's relative identity.</param>
    /// <param name="verbose">Whether each confirmed output is printed.</param>
    /// <param name="cancellationToken">The command token propagated to the shared writer.</param>
    /// <returns>Existing written, proprietary and unsupported counts; write failures propagate to the per-source caller.</returns>
    private static TextureExportCounts ExportTextures(
        IReadOnlyList<GrannyTextureExportItem> items,
        string textureOutput,
        string relativeSource,
        bool verbose, CancellationToken cancellationToken)
    {
        var exported = 0;
        var proprietaryBinkSkipped = 0;
        var unsupportedSkipped = 0;
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (item.Kind)
            {
                case GrannyTextureExportKind.Decoded:
                    var output = AweOperations.ExportModelTextureAsync(
                        new ModelTextureExportRequest(item, textureOutput, relativeSource), cancellationToken)
                        .GetAwaiter().GetResult();
                    exported++;
                    if (verbose)
                    {
                        AnsiConsole.MarkupLine(
                            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Granny.Texture"), Markup.Escape(Path.GetFileName(output))));
                    }

                    break;
                case GrannyTextureExportKind.ProprietaryBink:
                    proprietaryBinkSkipped++;
                    break;
                default:
                    unsupportedSkipped++;
                    break;
            }
        }

        return new TextureExportCounts(exported, proprietaryBinkSkipped, unsupportedSkipped);
    }

    /// <summary>
    ///     The installed payload root the loose textures are resolved against — the directory holding
    ///     <c>png/</c> or <c>omt/</c>, found by walking up from what was opened.
    /// </summary>
    private static string InstallRootOf(string input)
    {
        var directory = Directory.Exists(input) ? new DirectoryInfo(input) : new FileInfo(input).Directory;
        for (var i = 0; i < 6 && directory is not null; i++, directory = directory.Parent)
        {
            if (directory.EnumerateDirectories().Any(child =>
                    child.Name.Equals("png", StringComparison.OrdinalIgnoreCase) ||
                    child.Name.Equals("omt", StringComparison.OrdinalIgnoreCase)))
            {
                return directory.FullName;
            }
        }

        return Directory.Exists(input) ? input : Path.GetDirectoryName(input) ?? input;
    }

    internal static string[] Inputs(string input)
    {
        if (!Directory.Exists(input))
        {
            return [input];
        }

        var files = Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories)
            .Where(file => Path.GetExtension(file) is { } extension &&
                           (extension.Equals(".grn", StringComparison.OrdinalIgnoreCase) ||
                            extension.Equals(".gr2", StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        Array.Sort(files, static (left, right) =>
        {
            var insensitive = StringComparer.OrdinalIgnoreCase.Compare(left, right);
            return insensitive != 0
                ? insensitive
                : StringComparer.Ordinal.Compare(left, right);
        });
        return files;
    }

    private readonly record struct TextureExportCounts(
        int Exported,
        int ProprietaryBinkSkipped,
        int UnsupportedSkipped);
}
