using System.Globalization;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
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
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Creates the established mesh command and its source-processing subcommands.</summary>
    /// <returns>The command with unchanged option spellings and defaults.</returns>
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = Strings.GetString("Cli.Mesh.Input.Description")
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = Strings.GetString("Cli.Mesh.Output.Description"),
            DefaultValueFactory = _ => "TestOutput"
        };
        var splitOption = new Option<bool>("-s", "--split")
        {
            Description = Strings.GetString("Cli.Mesh.Split.Description")
        };
        var preserveSceneOption = new Option<bool>("--preserve-scene")
        {
            Description = Strings.GetString("Cli.Mesh.PreserveScene.Description")
        };
        var collisionOption = new Option<bool>("-c", "--collision")
        {
            Description = Strings.GetString("Cli.Mesh.Collision.Description")
        };
        var noEntitiesOption = new Option<bool>("--no-entities")
        {
            Description = Strings.GetString("Cli.Mesh.NoEntities.Description")
        };
        var iconsOption = new Option<bool>("--icons")
        {
            Description = Strings.GetString("Cli.Mesh.Icons.Description")
        };
        var scenarioOption = new Option<string?>("--scenario")
        {
            Description = Strings.GetString("Cli.Mesh.Scenario.Description")
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = Strings.GetString("Cli.Mesh.Verbose.Description")
        };

        var command = new Command("mesh", Strings.GetString("Cli.Mesh.Description"));
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(splitOption);
        command.Options.Add(preserveSceneOption);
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
            AnsiConsole.Console,
            parseResult.GetValue(preserveSceneOption),
            cancellationToken)));

        return command;
    }

    /// <summary>Discovers inputs and reports the established mesh export workflow through the process console.</summary>
    /// <param name="input">One OMT file or a directory of containers.</param>
    /// <param name="output">The existing flat or split output root.</param>
    /// <param name="split">Whether each shape receives its own output.</param>
    /// <param name="includeCollision">Whether nonrendered collision shapes are retained.</param>
    /// <param name="includeSprites">Whether sprites and entity meshes are assembled.</param>
    /// <param name="includeEditorIcons">Whether editor-only placements are included.</param>
    /// <param name="scenarioName">An optional explicit scenario for one merged container.</param>
    /// <param name="verbose">Whether each published file is reported.</param>
    /// <param name="cancellationToken">Cancels discovery boundaries, assembly and publication.</param>
    /// <returns>The unchanged zero success or one counted-failure exit code.</returns>
    internal static int Execute(
        string input, string output, bool split, bool includeCollision,
        bool includeSprites, bool includeEditorIcons, string? scenarioName, bool verbose,
        CancellationToken cancellationToken = default) =>
        Execute(input, output, split, includeCollision, includeSprites, includeEditorIcons, scenarioName, verbose,
            AnsiConsole.Console, cancellationToken);

    /// <summary>Runs the common per-level operation while preserving CLI discovery, scenario expansion and reporting.</summary>
    /// <param name="input">One original container or a recursively searched directory.</param>
    /// <param name="output">The caller's output root.</param>
    /// <param name="split">Whether individual original shapes are exported.</param>
    /// <param name="includeCollision">The existing collision inclusion policy.</param>
    /// <param name="includeSprites">The existing combined sprite and entity-mesh option.</param>
    /// <param name="includeEditorIcons">Whether editor-only objects are placed.</param>
    /// <param name="scenarioName">A selected scenario, forbidden for split or directory inputs.</param>
    /// <param name="verbose">Whether published paths and counts are reported individually.</param>
    /// <param name="console">The borrowed terminal sink, never replaced or disposed.</param>
    /// <param name="cancellationToken">Cancellation propagated through input and publication work.</param>
    /// <returns>Zero on successful completion, or one for existing command validation or counted file failures.</returns>
    /// <exception cref="OperationCanceledException">The requested export is canceled.</exception>
    internal static int Execute(
        string input, string output, bool split, bool includeCollision,
        bool includeSprites, bool includeEditorIcons, string? scenarioName, bool verbose,
        IAnsiConsole console, CancellationToken cancellationToken = default) =>
        Execute(input, output, split, includeCollision, includeSprites, includeEditorIcons, scenarioName, verbose,
            console, preserveScene: false, cancellationToken);

    /// <summary>Runs level export with explicit complete-scene preservation while retaining existing terminal output and defaults.</summary>
    /// <param name="input">One original container or a recursively searched directory.</param>
    /// <param name="output">The caller's output root.</param>
    /// <param name="split">Whether individual original shapes are exported; incompatible with complete scenes.</param>
    /// <param name="includeCollision">Whether nonrendered collision shapes are retained.</param>
    /// <param name="includeSprites">Whether sprites and entity meshes are assembled.</param>
    /// <param name="includeEditorIcons">Whether editor-only objects are placed.</param>
    /// <param name="scenarioName">An optional scenario for one merged container.</param>
    /// <param name="verbose">Whether published paths and counts are reported individually.</param>
    /// <param name="console">The borrowed terminal sink, never replaced or disposed.</param>
    /// <param name="preserveScene">Whether complete placed scenes, actor clips and viewer metadata are retained.
    /// Ordinary glTF viewers need not reproduce independent simultaneous loops or source rendering effects.</param>
    /// <param name="cancellationToken">Cancellation propagated through discovery, assembly and publication.</param>
    /// <returns>Zero on success, or one for invalid options or counted file failures.</returns>
    /// <exception cref="OperationCanceledException">The requested export is canceled.</exception>
    internal static int Execute(
        string input, string output, bool split, bool includeCollision,
        bool includeSprites, bool includeEditorIcons, string? scenarioName, bool verbose,
        IAnsiConsole console, bool preserveScene, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(console);
        cancellationToken.ThrowIfCancellationRequested();
        if (split && preserveScene)
        {
            console.MarkupLine(Strings.GetString("Cli.Mesh.ErrorPreserveSceneCannotBeCombinedWith"));
            return 1;
        }

        string[] files;
        var directoryInput = Directory.Exists(input);
        if (directoryInput)
        {
            if (scenarioName is not null)
            {
                console.MarkupLine(
                    Strings.GetString("Cli.Mesh.ErrorScenarioCanOnlyBeUsedWith"));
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
            console.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Mesh.ErrorNotFound"), Markup.Escape(input)));
            return 1;
        }

        if (split && scenarioName is not null)
        {
            console.MarkupLine(Strings.GetString("Cli.Mesh.ErrorScenarioAppliesToAssembledLevelsNot"));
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
                        totalTriangles += Write(document, destination, shape.Name, verbose, console, ref exported, cancellationToken);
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
                                string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Mesh.UnknownScenarioForAvailable"), scenarioName, Path.GetFileName(file), names));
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
                        var outputStem = selected is not null && selections.Count > 1 &&
                                         !string.Equals(selected.EntityStem, stem, StringComparison.OrdinalIgnoreCase)
                            ? $"{stem}--{selected.EntityStem}"
                            : stem;
                        var label = selected is null ? stem : $"{stem} [{selected.EntityStem}]";
                        var request = new LevelExportRequest(file, selected, levelOptions, output,
                            SanitizeStem(outputStem), BorrowedSource: source)
                        {
                            PreserveScene = preserveScene,
                            Assembled = summary => ReportAssembly(console, label, summary)
                        };
                        var result = AweOperations.ExportLevelAsync(request, cancellationToken).GetAwaiter().GetResult();
                        totalTriangles += ReportWritten(console, result.Export, verbose, ref exported);
                    }
                }
            }
            catch (Exception ex) when (
                ex is InvalidDataException or InvalidOperationException or NotSupportedException or IOException)
            {
                failed++;
                console.MarkupLine($"[red]{Markup.Escape(stem)}: {Markup.Escape(ex.Message)}[/]");
            }
        }

        stopwatch.Stop();
        console.MarkupLine(
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Mesh.ExportedModelSTrianglesInS"), exported, totalTriangles, (skipped > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Mesh.ContainerSWithoutGeometry"), skipped) : ""), (failed > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Mesh.Failed"), failed) : ""), stopwatch.Elapsed.TotalSeconds));

        return failed > 0 ? 1 : 0;
    }

    /// <summary>Formats the original assembly counts and warnings before encoding or output publication.</summary>
    /// <param name="console">The borrowed terminal sink.</param>
    /// <param name="label">The existing container and optional scenario label.</param>
    /// <param name="summary">Lightweight facts from the completed common assembly operation.</param>
    private static void ReportAssembly(IAnsiConsole console, string label, LevelExportSummary summary)
    {
        var entities = summary.SpriteCount + summary.MeshCount > 0
            ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Mesh.SpriteSMeshEsOfEntitIes"), summary.SpriteCount, summary.MeshCount, summary.EntityCount)
            : "";
        if (summary.SkyContainer is { } skyName) entities += string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Mesh.Sky"), skyName);
        console.MarkupLine(
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Mesh.ShapeSMaterialSTextureSTriangles"), Markup.Escape(label), summary.ShapeCount, summary.MaterialCount, summary.TextureCount, summary.TriangleCount, entities));
        foreach (var warning in summary.Warnings)
            console.MarkupLine($"  [yellow]{Markup.Escape(warning)}[/]");
    }

    /// <summary>Publishes one split shape through the existing model operation and preserves CLI file accounting.</summary>
    /// <param name="document">The captured individual shape.</param>
    /// <param name="outputDirectory">The existing split container destination.</param>
    /// <param name="stem">The original shape name before filename sanitizing.</param>
    /// <param name="verbose">Whether to print its committed path.</param>
    /// <param name="console">The borrowed output sink.</param>
    /// <param name="exported">The running count of published models.</param>
    /// <param name="cancellationToken">Cancels encoding or publication.</param>
    /// <returns>The published triangle count, or zero for absent geometry.</returns>
    private static int Write(
        LegacyModelDocument document, string outputDirectory, string stem, bool verbose, IAnsiConsole console, ref int exported,
        CancellationToken cancellationToken)
    {
        var result = AweOperations.ExportModelAsync(
            new ModelExportRequest(document, outputDirectory, SanitizeStem(stem)), cancellationToken).GetAwaiter().GetResult();
        return ReportWritten(console, result, verbose, ref exported);
    }

    /// <summary>Counts only published output and retains the original optional per-file report.</summary>
    /// <param name="console">The borrowed output sink.</param>
    /// <param name="result">The existing model publisher's path and count.</param>
    /// <param name="verbose">Whether to print the committed filename.</param>
    /// <param name="exported">The running count, incremented only when a path was returned.</param>
    /// <returns>The original writer's triangle count, or zero without a committed path.</returns>
    private static int ReportWritten(IAnsiConsole console, ModelExportResult result, bool verbose, ref int exported)
    {
        if (result.OutputPath is null)
        {
            return 0;
        }

        exported++;
        if (verbose)
        {
            console.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Mesh.Triangles"), Markup.Escape(Path.GetFileName(result.OutputPath)), result.Triangles));
        }

        return result.Triangles;
    }

    /// <summary>Preserves the command's filename-character replacement and empty-name fallback.</summary>
    /// <param name="stem">The original model or scenario output label.</param>
    /// <returns>The unchanged sanitized stem policy, without creating a directory.</returns>
    private static string SanitizeStem(string stem)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string([.. stem.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c)]).Trim();
        return cleaned.Length == 0 ? "model" : cleaned;
    }
}
