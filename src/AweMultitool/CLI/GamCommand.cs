using System.CommandLine;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Inspects the <c>.gam</c> entity files that place objects in a level.</summary>
public static class GamCommand
{
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "A .gam file, or a directory of them"
        };
        var jsonOption = new Option<string?>("-j", "--json")
        {
            Description = "Write one .json per level to this directory"
        };
        var classOption = new Option<string?>("-c", "--class")
        {
            Description = "List only objects of this class code or object tag, with every property"
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = "Report every object rather than a class census"
        };

        var command = new Command("gam", "Inspect level entity placement (.gam)");
        command.Arguments.Add(inputArgument);
        command.Options.Add(jsonOption);
        command.Options.Add(classOption);
        command.Options.Add(verboseOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(jsonOption),
            parseResult.GetValue(classOption),
            parseResult.GetValue(verboseOption),
            cancellationToken)));

        return command;
    }

    /// <summary>Inspects GAM files through bounded reads and exports requested JSON with per-file failure reporting.</summary>
    /// <param name="input">An existing GAM file or folder searched recursively.</param>
    /// <param name="jsonDirectory">The optional export root; relative source paths remain distinct.</param>
    /// <param name="classFilter">An optional exact class-code or object-tag filter.</param>
    /// <param name="verbose">Whether to list every object when no class filter is supplied.</param>
    /// <param name="cancellationToken">Cancels parsing and the shared script export operation.</param>
    /// <returns>Zero when all inputs parse; one for missing input or any reported parse failure.</returns>
    /// <exception cref="OperationCanceledException">The inspection or export is canceled.</exception>
    internal static int Execute(
        string input, string? jsonDirectory, string? classFilter, bool verbose,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string[] files;
        if (Directory.Exists(input))
        {
            files = Directory.GetFiles(input, "*.gam", SearchOption.AllDirectories);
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

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        var totalObjects = 0;
        var failed = 0;
        var classTotals = new SortedDictionary<string, int>(StringComparer.Ordinal);

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            GamLevel level;
            try
            {
                level = GamFile.ParseFile(file, cancellationToken: cancellationToken);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                failed++;
                AnsiConsole.MarkupLine(
                    $"[red]{Markup.Escape(Path.GetFileName(file))}: {Markup.Escape(ex.Message)}[/]");
                continue;
            }

            totalObjects += level.Objects.Count;
            foreach (var classCode in level.Objects.Select(entity => entity.ClassCode))
            {
                classTotals[classCode] = classTotals.GetValueOrDefault(classCode) + 1;
            }

            var length = new FileInfo(file).Length;
            var consumed = level.BytesConsumed == length
                ? "[green]exact[/]"
                : $"[yellow]{level.BytesConsumed:N0}/{length:N0} bytes[/]";

            AnsiConsole.MarkupLine(
                $"[green]{Markup.Escape(Path.GetFileName(file))}[/] " +
                $"id '{Markup.Escape(level.LevelId)}' {level.Objects.Count} object(s), {consumed}");

            if (classFilter is not null)
            {
                ReportFiltered(level, classFilter);
            }
            else if (verbose)
            {
                ReportObjects(level);
            }

            if (jsonDirectory is not null)
            {
                // Relative to the input directory, so a recursive run over several installs keeps
                // their same-named levels apart instead of overwriting one with the other.
                var relative = Directory.Exists(input)
                    ? Path.GetRelativePath(input, file)
                    : Path.GetFileName(file);
                ScriptExportOperation.Execute(new ScriptExportRequest(
                    level, Path.Combine(jsonDirectory, Path.ChangeExtension(relative, ".json"))), cancellationToken);
            }
        }

        if (files.Length > 1)
        {
            AnsiConsole.MarkupLine(
                $"\n[bold]{files.Length - failed}/{files.Length} file(s) parsed[/], " +
                $"{totalObjects:N0} object(s) across {classTotals.Count} class(es).");

            foreach (var (classCode, count) in classTotals.OrderByDescending(kv => kv.Value).Take(12))
            {
                AnsiConsole.MarkupLine($"    {Markup.Escape(classCode)} [grey]{count}[/]");
            }
        }

        return failed > 0 ? 1 : 0;
    }

    private static void ReportObjects(GamLevel level)
    {
        foreach (var entity in level.Objects)
        {
            var position = entity.Position;
            AnsiConsole.MarkupLine(
                $"    {Markup.Escape(entity.ClassCode)} {Markup.Escape(entity.Tag)} " +
                $"[grey]({position.X:F0}, {position.Y:F0}, {position.Z:F0}) " +
                $"{entity.Properties.Count} propert(ies)[/]");
        }
    }

    private static void ReportFiltered(GamLevel level, string filter)
    {
        foreach (var entity in level.Objects)
        {
            if (!entity.ClassCode.Equals(filter, StringComparison.OrdinalIgnoreCase) &&
                !entity.Tag.Equals(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            AnsiConsole.MarkupLine($"    [bold]{Markup.Escape(entity.ClassCode)} {Markup.Escape(entity.Tag)}[/]");
            foreach (var property in entity.Properties)
            {
                AnsiConsole.MarkupLine(
                    $"      {Markup.Escape(property.Name)} " +
                    $"[grey]{property.Kind}[/] = {Markup.Escape(property.Display())}");
            }
        }
    }
}
