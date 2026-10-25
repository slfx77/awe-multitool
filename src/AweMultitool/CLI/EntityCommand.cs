using System.Globalization;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Reads the generation-4 entity files — level files, class descriptions and scripts.</summary>
public static class EntityCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = Strings.GetString("Cli.Entity.Input.Description")
        };
        var outputOption = new Option<string?>("-o", "--output")
        {
            Description = Strings.GetString("Cli.Entity.Output.Description")
        };
        var jsonOption = new Option<string?>("-j", "--json")
        {
            Description = Strings.GetString("Cli.Entity.Json.Description")
        };
        var gridOption = new Option<string?>("-g", "--grid")
        {
            Description = Strings.GetString("Cli.Entity.Grid.Description")
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = Strings.GetString("Cli.Entity.Verbose.Description")
        };

        var command = new Command("entity", Strings.GetString("Cli.Entity.Description"));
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
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Entity.ErrorNotFound"), Markup.Escape(input)));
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
                AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Entity.Error"), Markup.Escape(ex.Message)));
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
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Entity.LevelFileSConsumingEveryByteObject"), Levels, LevelsComplete, Objects, Properties));
            }

            if (Defs > 0)
            {
                AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Entity.ClassDescriptionS"), Defs));
            }

            if (Scripts + Prose + EmptyScripts > 0)
            {
                AnsiConsole.MarkupLine(
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Entity.ScriptSProseEmpty"), Scripts, Prose, EmptyScripts));
            }

            if (Levels > LevelsComplete)
            {
                AnsiConsole.MarkupLine(
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Entity.LevelFileSStoppedShortAnObject"), Levels - LevelsComplete));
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
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Entity.Error2"), Markup.Escape(Path.GetFileName(file)), Markup.Escape(ex.Message)));
                Failed++;
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Entity.Error"), Markup.Escape(ex.Message)));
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
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Entity.ObjectSOfByteSWalkGrid"), Markup.Escape(level.Name), level.Objects.Count, level.BytesConsumed, level.Length, (level.HasWalkGrid ? Strings.GetString("Cli.Entity.Marked") : Strings.GetString("Cli.Entity.Empty"))));
                foreach (var entity in level.Objects)
                {
                    AnsiConsole.MarkupLine(
                        string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Entity.PropSTail"), entity.Offset, Markup.Escape(entity.Code), entity.Properties.Count, entity.TailLength, Markup.Escape(entity.Name)));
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
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Entity.KeyS"), Markup.Escape(def.Name), def.Resolved.Count));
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
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Entity.LineS"), Markup.Escape(script.Name), script.Lines.Count));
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
