using System.CommandLine;
using System.Diagnostics;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Exports OMT geometry to glTF binary (GLB).</summary>
public static class MeshCommand
{
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "An .omt file, or a directory of them"
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = "Output directory for .glb files",
            DefaultValueFactory = _ => "TestOutput"
        };
        var splitOption = new Option<bool>("-s", "--split")
        {
            Description = "Write one .glb per shape instead of one merged scene per container"
        };
        var collisionOption = new Option<bool>("-c", "--collision")
        {
            Description = "Include invisible collision volumes (BLOCKING_* shapes the engine never draws)"
        };
        var noEntitiesOption = new Option<bool>("--no-entities")
        {
            Description = "Skip the sprite billboards and 3D bodies placed by the level's .gam file"
        };
        var iconsOption = new Option<bool>("--icons")
        {
            Description = "Also place editor icons for logic objects (cameras, patrol points, triggers)"
        };
        var scenarioOption = new Option<string?>("--scenario")
        {
            Description = "Use this .gam entity-file stem when a single OMT has multiple scenarios"
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = "Report every exported model"
        };

        var command = new Command("mesh", "Export OMT level and prop geometry to glTF (.glb)");
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(splitOption);
        command.Options.Add(collisionOption);
        command.Options.Add(noEntitiesOption);
        command.Options.Add(iconsOption);
        command.Options.Add(scenarioOption);
        command.Options.Add(verboseOption);
        command.Subcommands.Add(ModelFormatsCommand.Create());
        command.Subcommands.Add(ModelInfoCommand.Create());
        command.Subcommands.Add(ModelDumpCommand.Create());
        command.Subcommands.Add(ModelValidateCommand.Create());
        command.Subcommands.Add(ModelFidelityCommand.Create());
        command.Subcommands.Add(ModelConvertCommand.Create());
        command.Subcommands.Add(ModelPackageCommand.Create());

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(outputOption)!,
            parseResult.GetValue(splitOption),
            parseResult.GetValue(collisionOption),
            !parseResult.GetValue(noEntitiesOption),
            parseResult.GetValue(iconsOption),
            parseResult.GetValue(scenarioOption),
            parseResult.GetValue(verboseOption),
            cancellationToken)));

        return command;
    }

    internal static int Execute(
        string input, string output, bool split, bool includeCollision,
        bool includeSprites, bool includeEditorIcons, string? scenarioName, bool verbose,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string[] files;
        var directoryInput = Directory.Exists(input);
        if (directoryInput)
        {
            if (scenarioName is not null)
            {
                AnsiConsole.MarkupLine(
                    "[red]Error:[/] --scenario can only be used with one OMT file; directory export expands every scenario.");
                return 1;
            }

            files = Directory.GetFiles(input, "*.omt", SearchOption.AllDirectories);
        }
        else if (File.Exists(input))
        {
            files = [input];
        }
        else
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Not found: {Markup.Escape(input)}");
            return 1;
        }

        if (split && scenarioName is not null)
        {
            AnsiConsole.MarkupLine("[red]Error:[/] --scenario applies to assembled levels, not --split shape export.");
            return 1;
        }

        var stopwatch = Stopwatch.StartNew();
        var exported = 0;
        var skipped = 0;
        var failed = 0;
        var totalTriangles = 0;

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!OmtFile.IsOmt(file))
            {
                continue;
            }

            var stem = Path.GetFileNameWithoutExtension(file);
            using var source = OmSceneSource.Open(file, cancellationToken: cancellationToken);
            var shapes = source.Entries.Where(e => e.Directory == OmtFile.ShapeType).ToArray();
            if (shapes.Length == 0)
            {
                skipped++;
                continue;
            }

            try
            {
                if (split)
                {
                    var destination = Path.Combine(output, stem);
                    foreach (var shape in shapes)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var document = OmSceneBuilder.BuildShape(source, shape, shape.Name, includeCollision,
                            cancellationToken: cancellationToken);
                        totalTriangles += Write(document, destination, shape.Name, verbose, ref exported, cancellationToken);
                    }
                }
                else
                {
                    var levelOptions = new LevelAssemblyOptions
                    {
                        IncludeCollision = includeCollision,
                        IncludeSprites = includeSprites,
                        IncludeEntityMeshes = includeSprites,
                        IncludeEditorIcons = includeEditorIcons
                    };

                    var available = LevelAssembler.Scenarios(file, cancellationToken);
                    IReadOnlyList<LevelScenario?> selections;
                    if (scenarioName is not null)
                    {
                        if (LevelAssembler.FindScenario(file, scenarioName, cancellationToken) is not { } selected)
                        {
                            var names = available.Count == 0
                                ? "none"
                                : string.Join(", ", available.Select(static item => item.EntityStem));
                            throw new InvalidOperationException(
                                $"Unknown scenario '{scenarioName}' for {Path.GetFileName(file)}; available: {names}.");
                        }

                        selections = [selected];
                    }
                    else if (directoryInput && available.Count > 0)
                    {
                        selections = [.. available.Cast<LevelScenario?>()];
                    }
                    else
                    {
                        selections = [null];
                    }

                    foreach (var selected in selections)
                    {
                        var assembly = LevelAssembler.Build(source, selected, levelOptions, cancellationToken);
                        var document = assembly.Document;
                        var entities = assembly.SpriteCount + assembly.MeshCount > 0
                            ? $", {assembly.SpriteCount} sprite(s) + {assembly.MeshCount} mesh(es) " +
                              $"of {assembly.EntityCount} entit(ies)"
                            : "";
                        if (assembly.SkyContainer is { } skyName)
                        {
                            entities += $", sky {skyName}";
                        }

                        var outputStem = selected is not null && selections.Count > 1 &&
                                         !string.Equals(selected.EntityStem, stem, StringComparison.OrdinalIgnoreCase)
                            ? $"{stem}--{selected.EntityStem}"
                            : stem;
                        var label = selected is null ? stem : $"{stem} [{selected.EntityStem}]";
                        AnsiConsole.MarkupLine(
                            $"[green]{Markup.Escape(label)}[/] {shapes.Length} shape(s), " +
                            $"{document.Materials.Count} material(s), {document.Textures.Count} texture(s), " +
                            $"{document.TriangleCount:N0} triangles{entities}");

                        foreach (var warning in assembly.Warnings)
                        {
                            AnsiConsole.MarkupLine($"  [yellow]{Markup.Escape(warning)}[/]");
                        }

                        totalTriangles += Write(document, output, outputStem, verbose, ref exported, cancellationToken);
                    }
                }
            }
            catch (Exception ex) when (
                ex is InvalidDataException or InvalidOperationException or NotSupportedException or IOException)
            {
                failed++;
                AnsiConsole.MarkupLine($"[red]{Markup.Escape(stem)}: {Markup.Escape(ex.Message)}[/]");
            }
        }

        stopwatch.Stop();
        AnsiConsole.MarkupLine(
            $"Exported [green]{exported}[/] model(s), {totalTriangles:N0} triangles" +
            (skipped > 0 ? $", {skipped} container(s) without geometry" : "") +
            (failed > 0 ? $", [red]{failed} failed[/]" : "") +
            $" in {stopwatch.Elapsed.TotalSeconds:F2}s");

        return failed > 0 ? 1 : 0;
    }

    private static int Write(
        LegacyModelDocument document, string outputDirectory, string stem, bool verbose, ref int exported,
        CancellationToken cancellationToken)
    {
        var (path, triangles) = AweOperations.ExportModelAsync(
            new ModelExportRequest(document, outputDirectory, SanitizeStem(stem)), cancellationToken).GetAwaiter().GetResult();
        if (path is null)
        {
            return 0;
        }

        exported++;
        if (verbose)
        {
            AnsiConsole.MarkupLine($"  {Markup.Escape(Path.GetFileName(path))} [grey]{triangles:N0} triangles[/]");
        }

        return triangles;
    }

    private static string SanitizeStem(string stem)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string([.. stem.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c)]).Trim();
        return cleaned.Length == 0 ? "model" : cleaned;
    }
}
