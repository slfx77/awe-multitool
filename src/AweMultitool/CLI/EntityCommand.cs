using System.CommandLine;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Reads the generation-4 entity files — level files, class descriptions and scripts.</summary>
public static class EntityCommand
{
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "A level file, a .def, a .txt script, or a directory of them"
        };
        var outputOption = new Option<string?>("-o", "--output")
        {
            Description = "Write each file's decoded contents as text into this directory"
        };
        var jsonOption = new Option<string?>("-j", "--json")
        {
            Description = "Write each level file's objects as JSON into this directory"
        };
        var gridOption = new Option<string?>("-g", "--grid")
        {
            Description = "Write each level's 512x512 walk grid as a PNG into this directory"
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = "List every object rather than a census"
        };

        var command = new Command("entity", "Read generation-4 level files, class descriptions and scripts");
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(jsonOption);
        command.Options.Add(gridOption);
        command.Options.Add(verboseOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(outputOption),
            parseResult.GetValue(jsonOption),
            parseResult.GetValue(gridOption),
            parseResult.GetValue(verboseOption),
            cancellationToken)));

        return command;
    }

    /// <summary>Inspects the original entity inputs and publishes the existing text, JSON and walk-grid outputs.</summary>
    /// <param name="input">A single file or an installation root.</param>
    /// <param name="output">Optional decoded-text destination root.</param>
    /// <param name="json">Optional level-object JSON destination root.</param>
    /// <param name="grid">Optional walk-grid PNG destination root.</param>
    /// <param name="verbose">Whether to list individual entities and file details.</param>
    /// <param name="cancellationToken">Cancellation during level discovery, bounded parsing, grid rendering and metadata publication.</param>
    /// <returns>The established zero success or one missing/failed-input result.</returns>
    internal static int Execute(
        string input,
        string? output,
        string? json,
        string? grid,
        bool verbose,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Directory.Exists(input) && !File.Exists(input))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Not found: {Markup.Escape(input)}");
            return 1;
        }

        var run = new EntityRun(input, output, json, grid, verbose);
        foreach (var file in Inputs(input, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            run.Read(file, cancellationToken);
        }

        run.Report();
        return run.Failed > 0 ? 1 : 0;
    }

    /// <summary>Retains the original mixed entity-input discovery and full-path ordering.</summary>
    /// <param name="input">The selected source file or installation.</param>
    /// <param name="cancellationToken">The command lifetime observed across level, definition and script discovery.</param>
    /// <returns>The same level, class-description and text-script source paths.</returns>
    private static string[] Inputs(string input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(input))
        {
            return [input];
        }

        var files = Gen4Catalog.Levelfiles(input, cancellationToken)
            .Concat(Gen4Catalog.Defs(input, cancellationToken))
            .Concat(Gen4Catalog.Scripts(input, cancellationToken))
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        return files;
    }

    /// <summary>One invocation's counters and writers, mirroring <c>SceneCommand.SceneRun</c>.</summary>
    private sealed class EntityRun(string input, string? output, string? json, string? grid, bool verbose)
    {
        public int Failed { get; private set; }

        private int Levels { get; set; }

        private int LevelsComplete { get; set; }

        private int Objects { get; set; }

        private int Properties { get; set; }

        private int Defs { get; set; }

        private int Scripts { get; set; }

        private int Prose { get; set; }

        private int EmptyScripts { get; set; }

        /// <summary>Parses levels or incrementally decoded text, closing the source before reporting or publication.</summary>
        /// <param name="file">The original input occurrence.</param>
        /// <param name="cancellationToken">The command lifetime for source reads, parsing and staged publication.</param>
        public void Read(string file, CancellationToken cancellationToken)
        {
            var extension = Path.GetExtension(file);
            var isDefinition = string.Equals(extension, ".def", StringComparison.OrdinalIgnoreCase);
            if (!isDefinition && !string.Equals(extension, ".txt", StringComparison.OrdinalIgnoreCase))
            {
                ReadLevel(file, cancellationToken);
                return;
            }

            DefFile? definition = null;
            Gen4ScriptFile? script = null;
            try
            {
                using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
                    bufferSize: 4096, FileOptions.SequentialScan);
                if (isDefinition)
                    definition = DefFile.Parse(source, Path.GetFileName(file), cancellationToken);
                else
                    script = Gen4ScriptFile.Parse(source, Path.GetFileName(file), cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(ex.Message)}");
                Failed++;
                return;
            }

            if (isDefinition)
            {
                ReadDef(definition!, file, cancellationToken);
            }
            else
            {
                ReadScript(script!, file, cancellationToken);
            }
        }

        public void Report()
        {
            if (Levels > 0)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Levels}[/] level file(s), [green]{LevelsComplete}[/] consuming every byte, " +
                    $"[green]{Objects}[/] object(s), [green]{Properties}[/] propertie(s)");
            }

            if (Defs > 0)
            {
                AnsiConsole.MarkupLine($"[green]{Defs}[/] class description(s)");
            }

            if (Scripts + Prose + EmptyScripts > 0)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Scripts}[/] script(s), [grey]{Prose}[/] prose, [grey]{EmptyScripts}[/] empty");
            }

            if (Levels > LevelsComplete)
            {
                AnsiConsole.MarkupLine(
                    $"[yellow]{Levels - LevelsComplete}[/] level file(s) stopped short — an object class " +
                    $"with no tail the reader knows");
            }
        }

        /// <summary>Sniffs and parses one original level handle, closing it before reporting or exporting the owned model.</summary>
        /// <param name="file">The original source path used for labels and destination names.</param>
        /// <param name="cancellationToken">Cancellation observed during metadata, grid reads and optional grid rendering.</param>
        private void ReadLevel(string file, CancellationToken cancellationToken)
        {
            LevelDocument level;
            try
            {
                using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
                    bufferSize: 4096, FileOptions.RandomAccess);
                if (!LevelFile.IsLevelFile(source, cancellationToken)) return;
                level = LevelFile.Parse(source, Path.GetFileName(file), cancellationToken);
            }
            catch (InvalidDataException ex)
            {
                AnsiConsole.MarkupLine(
                    $"[red]Error:[/] {Markup.Escape(Path.GetFileName(file))}: {Markup.Escape(ex.Message)}");
                Failed++;
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(ex.Message)}");
                Failed++;
                return;
            }

            Levels++;
            Objects += level.Objects.Count;
            Properties += level.Objects.Sum(o => o.Properties.Count);
            if (level.IsComplete)
            {
                LevelsComplete++;
            }

            if (verbose)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Markup.Escape(level.Name)}[/] [grey]{level.Objects.Count} object(s), " +
                    $"{level.BytesConsumed} of {level.Length} byte(s), " +
                    $"walk grid {(level.HasWalkGrid ? "marked" : "empty")}[/]");
                foreach (var entity in level.Objects)
                {
                    AnsiConsole.MarkupLine(
                        $"  [grey]{entity.Offset,8}[/] {Markup.Escape(entity.Code)} " +
                        $"[grey]{entity.Properties.Count} prop(s), tail {entity.TailLength}[/] " +
                        $"{Markup.Escape(entity.Name)}");
                }
            }

            if (output is not null)
            {
                EntityRecordExportOperation.Execute(
                    new EntityRecordExportRequest(level, Destination(file, output, ".txt")), cancellationToken);
            }

            if (json is not null)
            {
                EntityRecordExportOperation.Execute(
                    new EntityRecordExportRequest(level, Destination(file, json, ".json"), asJson: true), cancellationToken);
            }

            if (grid is not null && level.HasWalkGrid)
            {
                WriteGrid(level, file, cancellationToken);
            }
        }

        /// <summary>Reports a class definition and exports its resolved keys through the portable operation.</summary>
        /// <param name="def">The parsed class definition, independent of the already closed source.</param>
        /// <param name="file">The source identity used for labels and relative output paths.</param>
        /// <param name="cancellationToken">Cancellation before reporting and during staged publication.</param>
        private void ReadDef(DefFile def, string file, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Defs++;

            if (verbose)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Markup.Escape(def.Name)}[/] [grey]{def.Resolved.Count} key(s)[/]");
            }

            if (output is not null)
            {
                EntityRecordExportOperation.Execute(
                    new EntityRecordExportRequest(def, Destination(file, output, ".def.txt")), cancellationToken);
            }
        }

        /// <summary>Retains script/prose classification and exports nonempty scripts through the portable operation.</summary>
        /// <param name="script">The incrementally decoded lines and classification, independent of the source handle.</param>
        /// <param name="file">The source identity used for labels and relative output paths.</param>
        /// <param name="cancellationToken">Cancellation before reporting and during staged publication.</param>
        private void ReadScript(Gen4ScriptFile script, string file, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (script.IsEmpty)
            {
                EmptyScripts++;
            }
            else if (script.IsRecognizedScript)
            {
                Scripts++;
            }
            else
            {
                Prose++;
                return;
            }

            if (verbose && !script.IsEmpty)
            {
                AnsiConsole.MarkupLine(
                    $"[green]{Markup.Escape(script.Name)}[/] [grey]{script.Lines.Count} line(s)[/]");
            }

            if (output is not null && !script.IsEmpty)
            {
                EntityRecordExportOperation.Execute(
                    new EntityRecordExportRequest(script, Destination(file, output, ".script.txt")), cancellationToken);
            }
        }

        /// <summary>Exports the reported document through the same grid operation used by GUI jobs.</summary>
        /// <param name="level">The already parsed level; no second source read is needed.</param>
        /// <param name="file">The original input used by the unchanged CLI destination rules.</param>
        /// <param name="cancellationToken">The command lifetime retained through grid rendering.</param>
        private void WriteGrid(LevelDocument level, string file, CancellationToken cancellationToken)
        {
            Gen4GridExportOperation.Execute(new Gen4GridExportRequest(level, Destination(file, grid!, ".png")), cancellationToken);
        }

        private string Destination(string file, string root, string extension)
        {
            var relative = Directory.Exists(input)
                ? Path.GetRelativePath(input, file)
                : Path.GetFileName(file);
            return ArchiveExtractionPath.Resolve(root, Path.ChangeExtension(relative, extension));
        }
    }
}
