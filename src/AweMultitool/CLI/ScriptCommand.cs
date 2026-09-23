using System.CommandLine;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Script;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>
///     Decodes the obfuscated script and dialogue tables that carry the shooting script of five games.
/// </summary>
public static class ScriptCommand
{
    /// <summary>The extensions the five games use for the same container format.</summary>
    private static readonly string[] Extensions = ["*.sb2", "*.sb3", "*.sd2", "*.sbt"];

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "A script table, or a directory of them"
        };
        var outputOption = new Option<string?>("-o", "--output")
        {
            Description = "Write each table as decoded text into this directory"
        };
        var tsvOption = new Option<string?>("-t", "--tsv")
        {
            Description = "Write every line of every table into one tab-separated file"
        };
        var jsonOption = new Option<string?>("-j", "--json")
        {
            Description = "Write each table as JSON into this directory"
        };
        var dialogueOption = new Option<bool>("-d", "--dialogue")
        {
            Description = "Only the conversation tables, skipping the gameplay scripts"
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = "List every line rather than a census"
        };

        var command = new Command("script", "Decode script and dialogue tables");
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
            AnsiConsole.MarkupLine($"[red]Error:[/] Not found: {Markup.Escape(input)}");
            return 1;
        }

        var tables = 0;
        var lines = 0;
        var dialogue = 0;
        var skipped = 0;
        var failed = 0;
        var verbs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var merged = tsv is null ? null : new StringBuilder("file\tkind\tline\ttext\n");

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            byte[] data;
            try
            {
                data = File.ReadAllBytes(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(ex.Message)}");
                failed++;
                continue;
            }

            // Several games install save files under the same extensions as their scripts. The
            // sniffer turns them away on structure rather than on name, so they are skipped rather
            // than reported as failures.
            if (!ScriptTableFile.IsScriptTable(data))
            {
                skipped++;
                if (verbose)
                {
                    AnsiConsole.MarkupLine(
                        $"  [grey]{Markup.Escape(Path.GetFileName(file))} — not a script table[/]");
                }

                continue;
            }

            ScriptTable table;
            try
            {
                table = ScriptTableFile.Parse(data, Path.GetFileName(file));
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
            {
                AnsiConsole.MarkupLine(
                    $"[red]Error:[/] {Markup.Escape(Path.GetFileName(file))}: {Markup.Escape(ex.Message)}");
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
                    $"[green]{Markup.Escape(table.Name)}[/] " +
                    $"[grey]{table.Kind}, {table.Lines.Count} line(s)[/]");
                foreach (var line in table.Lines)
                {
                    AnsiConsole.MarkupLine($"  [grey]{line.Index,4}[/] {Markup.Escape(line.Text)}");
                }
            }

            if (output is not null)
            {
                WriteText(table, input, file, output);
            }

            if (json is not null)
            {
                WriteJson(table, input, file, json);
            }

            merged?.Append(BuildTsv(table, input, file));
        }

        if (merged is not null)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(tsv!));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(tsv!, merged.ToString());
            AnsiConsole.MarkupLine($"Wrote [green]{lines}[/] line(s) to {Markup.Escape(tsv!)}");
        }

        Report(tables, dialogue, lines, skipped, verbs, verbose);
        return failed > 0 ? 1 : 0;
    }

    private static void Report(
        int tables, int dialogue, int lines, int skipped,
        Dictionary<string, int> verbs, bool verbose)
    {
        AnsiConsole.MarkupLine(
            $"[green]{tables}[/] table(s): [green]{dialogue}[/] dialogue, " +
            $"[green]{tables - dialogue}[/] script, [green]{lines}[/] line(s)");

        if (skipped > 0)
        {
            AnsiConsole.MarkupLine($"[grey]{skipped} file(s) skipped — not script tables[/]");
        }

        if (verbose || verbs.Count == 0)
        {
            return;
        }

        AnsiConsole.MarkupLine($"[grey]{verbs.Count} distinct verb(s), most used:[/]");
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

    private static void WriteText(ScriptTable table, string input, string file, string output)
    {
        var destination = Destination(input, file, output, ".txt");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllText(destination, table.ToText());
    }

    private static void WriteJson(ScriptTable table, string input, string file, string output)
    {
        var lines = new JsonArray();
        foreach (var line in table.Lines)
        {
            var fields = new JsonArray();
            foreach (var field in line.Fields)
            {
                fields.Add(JsonValue.Create(field));
            }

            lines.Add(new JsonObject
            {
                ["index"] = line.Index,
                ["text"] = line.Text,
                ["fields"] = fields
            });
        }

        var document = new JsonObject
        {
            ["name"] = table.Name,
            ["kind"] = table.Kind.ToString(),
            ["lineCount"] = table.Lines.Count,
            ["lines"] = lines
        };

        var destination = Destination(input, file, output, ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllText(destination, document.ToJsonString(JsonOptions));
    }

    /// <summary>One row per line, so five games' dialogue lands in a single greppable file.</summary>
    private static StringBuilder BuildTsv(ScriptTable table, string input, string file)
    {
        var relative = Relative(input, file);
        var builder = new StringBuilder();

        foreach (var line in table.Lines)
        {
            builder.Append(relative).Append('\t')
                .Append(table.Kind).Append('\t')
                .Append(line.Index).Append('\t')
                // The text is already tab-separated, so its own tabs would break the columns.
                .Append(line.Text.Replace('\t', ' ')).Append('\n');
        }

        return builder;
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