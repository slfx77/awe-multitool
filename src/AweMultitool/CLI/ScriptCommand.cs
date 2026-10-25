using System.Globalization;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>
///     Decodes the obfuscated script and dialogue tables that carry the shooting script of five games.
/// </summary>
public static class ScriptCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>The extensions the five games use for the same container format.</summary>
    private static readonly string[] Extensions = ["*.sb2", "*.sb3", "*.sd2", "*.sbt"];

    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = Strings.GetString("Cli.Script.Input.Description")
        };
        var outputOption = new Option<string?>("-o", "--output")
        {
            Description = Strings.GetString("Cli.Script.Output.Description")
        };
        var tsvOption = new Option<string?>("-t", "--tsv")
        {
            Description = Strings.GetString("Cli.Script.Tsv.Description")
        };
        var jsonOption = new Option<string?>("-j", "--json")
        {
            Description = Strings.GetString("Cli.Script.Json.Description")
        };
        var dialogueOption = new Option<bool>("-d", "--dialogue")
        {
            Description = Strings.GetString("Cli.Script.Dialogue.Description")
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = Strings.GetString("Cli.Script.Verbose.Description")
        };

        var command = new Command("script", Strings.GetString("Cli.Script.Description"));
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(tsvOption);
        command.Options.Add(jsonOption);
        command.Options.Add(dialogueOption);
        command.Options.Add(verboseOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(outputOption),
            parseResult.GetValue(tsvOption),
            parseResult.GetValue(jsonOption),
            parseResult.GetValue(dialogueOption),
            parseResult.GetValue(verboseOption),
            cancellationToken)));

        return command;
    }

    /// <summary>Decodes each accepted source once and streams merged rows while retaining independent table exports.</summary>
    /// <param name="input">A single source or the recursively searched source directory.</param>
    /// <param name="output">Optional decoded text directory.</param>
    /// <param name="tsv">Optional exact merged TSV destination.</param>
    /// <param name="json">Optional structured JSON directory.</param>
    /// <param name="dialogueOnly">Whether to exclude gameplay tables.</param>
    /// <param name="verbose">Whether to print every accepted line and skipped source.</param>
    /// <param name="cancellationToken">Cancels during source reads, between sources, serialization and publication.</param>
    /// <returns>One when an input cannot be read or parsed; otherwise zero. Output failures propagate.</returns>
    /// <remarks>The local ReadTables iterator reads, reports and independently exports each accepted table before
    /// lending it to the merged writer, in the existing sorted source order with unchanged relative names.</remarks>
    internal static int Execute(
        string input,
        string? output,
        string? tsv,
        string? json,
        bool dialogueOnly,
        bool verbose,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string[] files;
        if (Directory.Exists(input))
        {
            files =
            [
                .. Extensions
                    .SelectMany(pattern => Directory.GetFiles(input, pattern, SearchOption.AllDirectories))
                    .Order(StringComparer.OrdinalIgnoreCase)
            ];
        }
        else if (File.Exists(input))
        {
            files = [input];
        }
        else
        {
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Script.ErrorNotFound"), Markup.Escape(input)));
            return 1;
        }

        var tables = 0;
        var lines = 0;
        var dialogue = 0;
        var skipped = 0;
        var failed = 0;
        var verbs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var outputsPerFile = (output is null ? 0 : 1) + (json is null ? 0 : 1);
        IReadOnlyList<string> destinations = [];
        if (outputsPerFile != 0)
        {
            var original = new List<string>();
            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (output is not null) original.Add(Destination(input, file, output, ".txt"));
                if (json is not null) original.Add(Destination(input, file, json, ".json"));
            }
            // One complete tree catches equal files and file/directory aliases across all requested roots.
            destinations = ScriptExportDestinations.PlanPaths(original, tsv, cancellationToken);
        }

        if (tsv is not null)
        {
            AweOperations.ExportScriptTsvAsync(ScriptTableTsvRequest.FromProducer(_ => ReadTables(), tsv),
                cancellationToken).GetAwaiter().GetResult();
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Script.WroteLineSTo"), lines, Markup.Escape(tsv)));
        }
        else
        {
            using var tablesToRead = ReadTables().GetEnumerator();
            while (tablesToRead.MoveNext())
            {
                // Enumeration performs the independent exports; no merged representation was requested.
            }
        }

        Report(tables, dialogue, lines, skipped, verbs, verbose);
        return failed > 0 ? 1 : 0;

        // Read and independently export each accepted table before lending it to the merged writer.
        IEnumerable<(ScriptTable Table, string RelativePath)> ReadTables()
        {
            for (var sourceIndex = 0; sourceIndex < files.Length; sourceIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var file = files[sourceIndex];

                ScriptTable table;
                try
                {
                    using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
                        bufferSize: 4096, FileOptions.SequentialScan);
                    table = ScriptTableFile.ReadWithHash(source, Path.GetFileName(file), cancellationToken).Table;
                }
                catch (InvalidDataException)
                {
                    // The stream reader applies the sniffer's same count and exact-consumption rules.
                    // Save files sharing these extensions therefore keep their existing skipped result.
                    skipped++;
                    if (verbose)
                    {
                        AnsiConsole.MarkupLine(
                            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Script.NotAScriptTable"), Markup.Escape(Path.GetFileName(file))));
                    }

                    continue;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Script.Error"), Markup.Escape(ex.Message)));
                    failed++;
                    continue;
                }
                catch (NotSupportedException ex)
                {
                    AnsiConsole.MarkupLine(
                        string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Script.Error2"), Markup.Escape(Path.GetFileName(file)), Markup.Escape(ex.Message)));
                    failed++;
                    continue;
                }

                if (dialogueOnly && table.Kind != ScriptTableKind.Dialogue)
                {
                    continue;
                }

                tables++;
                lines += table.Lines.Count;
                if (table.Kind == ScriptTableKind.Dialogue)
                {
                    dialogue++;
                }
                else
                {
                    CountVerbs(table, verbs);
                }

                if (verbose)
                {
                    AnsiConsole.MarkupLine(
                        string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Script.LineS"), Markup.Escape(table.Name), table.Kind, table.Lines.Count));
                    foreach (var line in table.Lines)
                    {
                        AnsiConsole.MarkupLine($"  [grey]{line.Index,4}[/] {Markup.Escape(line.Text)}");
                    }
                }

                if (output is not null)
                {
                    ScriptExportOperation.Execute(new ScriptExportRequest(
                        table, destinations[sourceIndex * outputsPerFile]), cancellationToken);
                }

                if (json is not null)
                {
                    ScriptExportOperation.Execute(new ScriptExportRequest(
                        table, destinations[sourceIndex * outputsPerFile + (output is null ? 0 : 1)], asJson: true), cancellationToken);
                }

                yield return (table, Relative(input, file));
            }
        }
    }

    private static void Report(
        int tables, int dialogue, int lines, int skipped,
        Dictionary<string, int> verbs, bool verbose)
    {
        AnsiConsole.MarkupLine(
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Script.TableSDialogueScriptLineS"), tables, dialogue, tables - dialogue, lines));

        if (skipped > 0)
        {
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Script.FileSSkippedNotScriptTables"), skipped));
        }

        if (verbose || verbs.Count == 0)
        {
            return;
        }

        AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Script.DistinctVerbSMostUsed"), verbs.Count));
        foreach (var (verb, count) in verbs.OrderByDescending(v => v.Value).ThenBy(v => v.Key).Take(12))
        {
            AnsiConsole.MarkupLine($"  {Markup.Escape(verb),-16} [grey]{count}[/]");
        }
    }

    /// <summary>
    ///     Counts the first field of every line of a gameplay script.
    /// </summary>
    /// <remarks>
    ///     Generation 2 separates a verb from its arguments with a tab and generation 3 with a space, so
    ///     the first token is taken either way. Without that, a generation-3 line like
    ///     <c>fade out</c> would be counted as a verb called "fade out" rather than <c>fade</c>.
    /// </remarks>
    private static void CountVerbs(ScriptTable table, Dictionary<string, int> verbs)
    {
        foreach (var line in table.Lines)
        {
            var first = line.Fields[0];
            var space = first.IndexOf(' ', StringComparison.Ordinal);
            var verb = (space >= 0 ? first[..space] : first).Trim();
            if (verb.Length == 0)
            {
                continue;
            }

            verbs[verb] = verbs.TryGetValue(verb, out var count) ? count + 1 : 1;
        }
    }

    private static string Destination(string input, string file, string output, string extension)
    {
        var relative = Path.ChangeExtension(Relative(input, file), extension);
        return ArchiveExtractionPath.Resolve(output, relative);
    }

    /// <summary>The file's path below the opened directory, so an export mirrors the game's tree.</summary>
    private static string Relative(string input, string file)
    {
        return Directory.Exists(input)
            ? Path.GetRelativePath(input, file)
            : Path.GetFileName(file);
    }
}
