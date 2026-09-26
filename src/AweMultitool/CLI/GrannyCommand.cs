using System.CommandLine;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Reads Granny 1 and Granny 2 models and exports them as glTF.</summary>
public static class GrannyCommand
{
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "A .grn/.gr2 model or a directory of them"
        };
        var outputOption = new Option<string?>("-o", "--output")
        {
            Description = "Write each model as a .glb into this directory"
        };
        var texturesOption = new Option<string?>("--textures")
        {
            Description =
                "Write decoded textures as PNG beneath this directory (unsupported GR2 Bink revisions are skipped)"
        };
        var animateOption = new Option<bool>("-a", "--animate")
        {
            Description = "Play a self-contained Granny 1 model's own animation"
        };
        var animationOption = new Option<string?>("--animation")
        {
            Description = "Apply this explicit .grn or .gr2 animation file to one model of the same Granny generation"
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = "List every model rather than a census"
        };

        var command = new Command(
            "granny",
            "Read Granny 1/2 models and export them as glTF, with optional explicit animation");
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

    internal static int Execute(string input, string? output, bool verbose,
        CancellationToken cancellationToken = default)
    {
        return Execute(input, output, null, false, null, verbose, cancellationToken);
    }

    internal static int Execute(
        string input, string? output, bool animate, bool verbose,
        CancellationToken cancellationToken = default)
    {
        return Execute(input, output, null, animate, null, verbose, cancellationToken);
    }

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
            AnsiConsole.MarkupLine($"[red]Error:[/] Not found: {Markup.Escape(input)}");
            return 1;
        }

        Gr2TypeTree? animationTree = null;
        var externalGranny1Animation = false;
        if (animationPath is not null)
        {
            if (animate)
            {
                AnsiConsole.MarkupLine(
                    "[red]Error:[/] --animate and --animation cannot be used together.");
                return 1;
            }

            if (Directory.Exists(input))
            {
                AnsiConsole.MarkupLine(
                    "[red]Error:[/] --animation requires one Granny model file, not a directory.");
                return 1;
            }

            externalGranny1Animation = Path.GetExtension(input).Equals(".grn", StringComparison.OrdinalIgnoreCase);
            if (!externalGranny1Animation && !Path.GetExtension(input).Equals(".gr2", StringComparison.OrdinalIgnoreCase))
            {
                AnsiConsole.MarkupLine(
                    "[red]Error:[/] --animation can only be applied to a Granny 1 .grn or Granny 2 .gr2 model.");
                return 1;
            }

            if (!File.Exists(animationPath))
            {
                AnsiConsole.MarkupLine(
                    $"[red]Error:[/] Animation not found: {Markup.Escape(animationPath)}");
                return 1;
            }

            if (!Path.GetExtension(animationPath).Equals(externalGranny1Animation ? ".grn" : ".gr2", StringComparison.OrdinalIgnoreCase))
            {
                AnsiConsole.MarkupLine(externalGranny1Animation
                    ? "[red]Error:[/] --animation must name a Granny 1 .grn file."
                    : "[red]Error:[/] --animation must name a Granny 2 .gr2 file.");
                return 1;
            }

            if (!externalGranny1Animation)
            {
                try
                {
                    var animationData = File.ReadAllBytes(animationPath);
                    if (!Gr2Container.IsGranny2(animationData))
                    {
                        AnsiConsole.MarkupLine(
                            $"[red]Error:[/] {Markup.Escape(Path.GetFileName(animationPath))} is not a Granny 2 file.");
                        return 1;
                    }

                    animationTree = Gr2TypeTree.Parse(Gr2Container.Parse(
                        animationData, Path.GetFileName(animationPath)));
                    if (Gr2AnimationReader.Read(animationTree).Count == 0)
                    {
                        throw new InvalidDataException(
                            "does not contain any Granny 2 animation clips.");
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    var animationName = Path.GetFileName(animationPath);
                    var diagnostic = ex.Message.StartsWith(
                        animationName + ":", StringComparison.Ordinal)
                        ? ex.Message
                        : $"{animationName}: {ex.Message}";
                    AnsiConsole.MarkupLine(
                        $"[red]Error:[/] {Markup.Escape(diagnostic)}");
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
                // The explicit Granny 1 loader owns its model and animation reads and binding.
                var data = externalGranny1Animation ? Array.Empty<byte>() : File.ReadAllBytes(file);
                var name = Path.GetFileNameWithoutExtension(file);
                var relativeSource = plan.RelativeSourcePath;
                if (animationTree is not null && !Gr2Container.IsGranny2(data))
                {
                    throw new InvalidDataException(
                        $"Model '{Path.GetFileName(file)}' is not a Granny 2 file.");
                }

                LegacyModelDocument? document;
                if (Gr2Container.IsGranny2(data))
                {
                    if (animate)
                    {
                        throw new InvalidDataException(
                            "--animate selects a self-contained Granny 1 animation and cannot be " +
                            "used with a Granny 2 model. Use --animation <clip.gr2> instead.");
                    }

                    var modelTree = Gr2TypeTree.Parse(Gr2Container.Parse(
                        data, Path.GetFileName(file)));
                    if (textureOutput is not null)
                    {
                        var textureCounts = ExportTextures(
                            GrannyTextureExporter.FromGranny2(modelTree, cancellationToken),
                            textureOutput,
                            relativeSource,
                            verbose, cancellationToken);
                        texturesExported += textureCounts.Exported;
                        proprietaryBinkSkipped += textureCounts.ProprietaryBinkSkipped;
                        unsupportedTexturesSkipped += textureCounts.UnsupportedSkipped;
                    }

                    Func<string, ModelTexture?> resolveTexture = textureName =>
                        library.Resolve(file, textureName, false, cancellationToken);
                    document = animationTree is null
                        ? Gr2ModelBuilder.Build(modelTree, name, resolveTexture, cancellationToken: cancellationToken)
                        : Gr2ModelBuilder.Build(
                            modelTree, animationTree, name, resolveTexture, cancellationToken: cancellationToken);
                }
                else
                {
                    document = externalGranny1Animation
                        ? GrannyModelLoader.Load(file, library, animationPath: animationPath, cancellationToken: cancellationToken)
                        : GrnModelBuilder.Build(
                            GrannyFile.Parse(data, Path.GetFileName(file)),
                            name,
                            textureName => library.Resolve(file, textureName, cancellationToken),
                            animate);

                    if (textureOutput is not null && document is not null)
                    {
                        var textureCounts = ExportTextures(
                            GrannyTextureExporter.FromDocument(document),
                            textureOutput,
                            relativeSource,
                            verbose, cancellationToken);
                        texturesExported += textureCounts.Exported;
                    }
                }

                if (animationPath is not null &&
                    (document is null || !HasAnimationChannels(document)))
                {
                    throw new InvalidDataException(
                        $"Animation '{Path.GetFileName(animationPath)}' has no channels matching " +
                        $"model '{Path.GetFileName(file)}'.");
                }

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
                        $"[green]{Markup.Escape(document.Name)}[/] [grey]{bones} bone(s), " +
                        $"{document.TriangleCount} triangle(s)[/]");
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
                    $"[red]Error:[/] {Markup.Escape(diagnostic)}");
                failed++;
            }
        }

        var textureSummary = "";
        if (textureOutput is not null)
        {
            textureSummary = $", [green]{texturesExported}[/] texture(s) exported, " +
                             $"[yellow]{proprietaryBinkSkipped}[/] proprietary Bink skipped";
            if (unsupportedTexturesSkipped > 0)
            {
                textureSummary +=
                    $", [yellow]{unsupportedTexturesSkipped}[/] unsupported skipped";
            }
        }

        AnsiConsole.MarkupLine(
            $"[green]{models}[/] model(s), [green]{meshes}[/] mesh(es), [green]{textured}[/] textured" +
            (animate || animationPath is not null ? $", [green]{animated}[/] animated" : "") +
            $", [green]{triangles}[/] triangle(s)" +
            (output is not null ? $", [green]{exported}[/] exported" : "") +
            textureSummary);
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
                            $"  [green]{Markup.Escape(Path.GetFileName(output))}[/] [grey]texture[/]");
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

    private static bool HasAnimationChannels(LegacyModelDocument document)
    {
        return document.SkeletalAnimations.Any(clip =>
            clip.Tracks.Any(track =>
                track.Translations is { Count: > 0 } ||
                track.Rotations is { Count: > 0 } ||
                track.Scales is { Count: > 0 }) ||
            clip.MatrixTracks.Any(track =>
                track.Times.Count > 0 && track.Matrices.Count > 0));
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
