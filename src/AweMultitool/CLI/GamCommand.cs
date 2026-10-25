using System.Globalization;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Inspects the <c>.gam</c> entity files that place objects in a level.</summary>
public static class GamCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = Strings.GetString("Cli.Gam.Input.Description")
        };
        var jsonOption = new Option<string?>("-j", "--json")
        {
            Description = Strings.GetString("Cli.Gam.Json.Description")
        };
        var classOption = new Option<string?>("-c", "--class")
        {
            Description = Strings.GetString("Cli.Gam.Class.Description")
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = Strings.GetString("Cli.Gam.Verbose.Description")
        };

        var command = new Command("gam", Strings.GetString("Cli.Gam.Description"));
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
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Gam.ErrorNotFound"), Markup.Escape(input)));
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
                : string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Gam.Bytes"), level.BytesConsumed, length);

            AnsiConsole.MarkupLine(
                string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Gam.IdObjectS"), Markup.Escape(Path.GetFileName(file)), Markup.Escape(level.LevelId), level.Objects.Count, consumed));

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
                string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Gam.FileSParsedObjectSAcrossClass"), files.Length - failed, files.Length, totalObjects, classTotals.Count));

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
                string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Gam.PropertIes"), Markup.Escape(entity.ClassCode), Markup.Escape(entity.Tag), position.X, position.Y, position.Z, entity.Properties.Count));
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
