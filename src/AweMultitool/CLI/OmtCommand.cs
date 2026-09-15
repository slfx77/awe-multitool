using System.CommandLine;
using AweMultitool.Core.Formats.Omt;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Read-only inspection of OMT containers: chunk-type census and per-chunk listing.</summary>
public static class OmtCommand
{
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "An .omt file, or a directory of them"
        };
        var listOption = new Option<bool>("-l", "--list")
        {
            Description = "List every chunk rather than just the type census"
        };

        var command = new Command("omt", "Inspect OMT container structure");
        command.Arguments.Add(inputArgument);
        command.Options.Add(listOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(listOption),
            cancellationToken)));

        return command;
    }

    internal static int Execute(string input, bool list, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string[] files;
        if (Directory.Exists(input))
        {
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

        if (files.Length == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No .omt files found.[/]");
            return 0;
        }

        var totals = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var failed = 0;

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                using var source = File.OpenRead(file);
                var entries = OmtFile.Read(source, cancellationToken).Entries;
                // The directory reader restores the stream position and already validates this header.
                var header = new byte[8];
                source.ReadExactly(header);
                var byType = entries
                    .GroupBy(e => e.Directory, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

                foreach (var (type, count) in byType)
                {
                    totals[type] = totals.GetValueOrDefault(type) + count;
                }

                var summary = string.Join(", ", byType.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => $"{kv.Key}={kv.Value}"));
                AnsiConsole.MarkupLine(
                    $"[green]{Markup.Escape(Path.GetFileName(file))}[/] " +
                    $"v{OmtFile.GetVersion(header)} [grey]{source.Length:N0} bytes[/]  {summary}");

                if (list)
                {
                    foreach (var entry in entries)
                    {
                        // Square brackets open a markup tag, so the id has to be escaped like any
                        // other literal text.
                        AnsiConsole.MarkupLine(
                            $"    {Markup.Escape($"[{entry.Id}]")} {Markup.Escape(entry.FullName)} " +
                            $"[grey]@{entry.Offset:N0} {entry.Size:N0} bytes[/]");
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                failed++;
                AnsiConsole.MarkupLine(
                    $"[red]{Markup.Escape(Path.GetFileName(file))}: {Markup.Escape(ex.Message)}[/]");
            }
        }

        if (files.Length > 1)
        {
            AnsiConsole.MarkupLine(
                $"\n[bold]{files.Length - failed}/{files.Length} file(s) parsed.[/] Chunk totals: " +
                string.Join(", ", totals.Select(kv => $"{kv.Key}={kv.Value}")));
        }

        return failed > 0 ? 1 : 0;
    }
}
