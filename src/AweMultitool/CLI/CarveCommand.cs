using System.CommandLine;
using System.Diagnostics;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>
///     Recovers superseded assets from the unreferenced regions of OMT containers — data the authoring
///     tool released but never cleared.
/// </summary>
public static class CarveCommand
{
    /// <summary>Creates the existing carving command and its input, filtering and output options.</summary>
    /// <returns>A portable command that retains its established arguments and defaults.</returns>
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "An .omt file or a directory of them"
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = "Output directory for recovered assets",
            DefaultValueFactory = _ => "TestOutput/carved"
        };
        var listOption = new Option<bool>("-l", "--list")
        {
            Description = "Report findings without writing them"
        };
        var kindOption = new Option<CarvedKind?>("-k", "--kind")
        {
            Description = "Restrict to one kind of asset"
        };
        var silentOption = new Option<bool>("-a", "--all")
        {
            Description = "Include finds that only duplicate a live chunk or hold silence"
        };

        var command = new Command("carve", "Recover deleted assets from OMT free space");
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(listOption);
        command.Options.Add(kindOption);
        command.Options.Add(silentOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(outputOption)!,
            parseResult.GetValue(listOption),
            parseResult.GetValue(kindOption),
            parseResult.GetValue(silentOption),
            cancellationToken)));

        return command;
    }

    /// <summary>Scans each selected container through a retained stream and reports or exports its recovered assets.</summary>
    /// <param name="input">One source file or a recursively enumerated directory.</param>
    /// <param name="output">The original per-container output root.</param>
    /// <param name="list">Whether to report candidates without creating output.</param>
    /// <param name="kind">Optional recovery-kind filter.</param>
    /// <param name="includeAll">Whether duplicate and silent candidates are included.</param>
    /// <param name="cancellationToken">Cancels scanning and per-item publication.</param>
    /// <returns>One for a missing input or reported item/container failure; otherwise zero.</returns>
    internal static int Execute(
        string input, string output, bool list, CarvedKind? kind, bool includeAll,
        CancellationToken cancellationToken = default)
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

        var stopwatch = Stopwatch.StartNew();
        var run = new CarveRun();

        Span<byte> header = stackalloc byte[8];
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var source = File.OpenRead(file);
            var read = source.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            source.Position = 0;
            cancellationToken.ThrowIfCancellationRequested();
            if (OmtFile.IsOmt(header[..read]))
            {
                CarveFile(file, source, output, list, kind, includeAll, run, cancellationToken);
            }
        }

        stopwatch.Stop();
        WriteSummary(run, list, output, stopwatch.Elapsed);
        return run.Failed > 0 ? 1 : 0;
    }

    /// <summary>Applies the existing candidate filters and failure counts to one borrowed container.</summary>
    /// <param name="file">The source filename used for reporting and its output subdirectory.</param>
    /// <param name="source">The open container, retained until every item finishes.</param>
    /// <param name="output">The selected destination root.</param>
    /// <param name="list">Whether output is disabled.</param>
    /// <param name="kind">Optional kind filter applied before duplicate and silence counts.</param>
    /// <param name="includeAll">Whether all candidates are reported.</param>
    /// <param name="run">The invocation's existing cumulative results.</param>
    /// <param name="cancellationToken">Cancels recovery and export without converting cancellation into item failure.</param>
    private static void CarveFile(
        string file, FileStream source, string output, bool list, CarvedKind? kind, bool includeAll,
        CarveRun run, CancellationToken cancellationToken)
    {
        IReadOnlyList<CarvedAsset> assets;
        try
        {
            run.OrphanedBytes += MeasureUnreferenced(source, cancellationToken);
            assets = OmtCarver.Carve(source, cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            run.Failed++;
            AnsiConsole.MarkupLine(
                $"[red]{Markup.Escape(Path.GetFileName(file))}: {Markup.Escape(ex.Message)}[/]");
            return;
        }

        if (kind is not null)
        {
            assets = [.. assets.Where(asset => asset.Kind == kind)];
        }

        if (!includeAll)
        {
            run.Duplicate += assets.Count(asset => asset.IsDuplicate);
            run.Silent += assets.Count(asset => asset.IsSilent && !asset.IsDuplicate);
            assets = [.. assets.Where(asset => asset.IsUnique)];
        }

        if (assets.Count == 0)
        {
            return;
        }

        AnsiConsole.MarkupLine(
            $"[green]{Markup.Escape(Path.GetFileName(file))}[/] [grey]{assets.Count} recovered[/]");

        var destination = Path.Combine(output, Path.GetFileNameWithoutExtension(file));
        foreach (var asset in assets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            run.Totals[asset.Kind] = run.Totals.GetValueOrDefault(asset.Kind) + 1;
            run.RecoveredBytes += asset.Length;

            var origin = asset.Origin == CarvedOrigin.FreeBlock ? "free block" : "gap";
            var tags = string.Concat(
                asset.IsDuplicate ? " [yellow](duplicate)[/]" : "",
                asset.IsSilent ? " [yellow](silent)[/]" : "");
            AnsiConsole.MarkupLine(
                $"  [blue]{asset.Kind}[/] @{asset.Offset:N0} " +
                $"[grey]{asset.Length:N0} bytes, {origin} — {Markup.Escape(asset.Description)}[/]{tags}");

            if (!list)
            {
                run.Failed += Write(source, asset, destination, cancellationToken);
            }
        }
    }

    /// <summary>
    ///     Writes one recovered asset. Canvases are decoded to PNG so they are viewable; everything else
    ///     is written as the raw payload, which for a wave is already a playable file.
    /// </summary>
    /// <param name="source">The retained container handle, borrowed until publication completes.</param>
    /// <param name="asset">The exact recovered extent and established suggested name.</param>
    /// <param name="destination">The per-container output directory.</param>
    /// <param name="cancellationToken">Cancels the registered operation before publication.</param>
    /// <returns>One for an expected item failure; otherwise zero.</returns>
    private static int Write(FileStream source, CarvedAsset asset, string destination, CancellationToken cancellationToken)
    {
        try
        {
            AweOperations.ExportCarvedAsync(new CarvedAssetExportRequest(source.SafeFileHandle, asset, destination),
                cancellationToken).GetAwaiter().GetResult();

            return 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or UnauthorizedAccessException)
        {
            AnsiConsole.MarkupLine($"    [red]{Markup.Escape(asset.SuggestedName)}: {Markup.Escape(ex.Message)}[/]");
            return 1;
        }
    }

    /// <summary>Total bytes the directory does not account for, to frame how much was recovered.</summary>
    /// <param name="source">The borrowed container positioned at its first byte.</param>
    /// <param name="cancellationToken">Cancels directory parsing.</param>
    /// <returns>The unchanged sum of free-block and gap extents, including existing overlap behavior.</returns>
    private static long MeasureUnreferenced(FileStream source, CancellationToken cancellationToken)
    {
        var directory = OmtFile.Read(source, cancellationToken);
        return OmtCarver.EnumerateUnreferencedRanges(checked((int)source.Length), directory)
            .Sum(range => (long)(range.End - range.Start));
    }

    /// <summary>Reports the established recovered-byte, kind, skipped-item and elapsed-time summary.</summary>
    /// <param name="run">The accumulated invocation results.</param>
    /// <param name="list">Whether no output was requested.</param>
    /// <param name="output">The destination displayed after exports.</param>
    /// <param name="elapsed">The measured invocation duration.</param>
    private static void WriteSummary(CarveRun run, bool list, string output, TimeSpan elapsed)
    {
        var reasons = new List<string>();
        if (run.Duplicate > 0)
        {
            reasons.Add($"{run.Duplicate} duplicated a live chunk");
        }

        if (run.Silent > 0)
        {
            reasons.Add($"{run.Silent} silent");
        }

        var skipped = reasons.Count > 0 ? $" [grey](skipped: {string.Join(", ", reasons)})[/]" : "";

        if (run.Recovered == 0)
        {
            AnsiConsole.MarkupLine($"[yellow]No unique content found.[/]{skipped}");
            return;
        }

        var breakdown = string.Join(", ", run.Totals
            .OrderBy(pair => pair.Key.ToString(), StringComparer.Ordinal)
            .Select(pair => $"{pair.Value} {pair.Key.ToString().ToLowerInvariant()}"));

        AnsiConsole.MarkupLine(
            $"\n[bold]Recovered {run.Recovered}[/] unique asset(s) — {breakdown}{skipped}" +
            $"{(run.Failed > 0 ? $", [red]{run.Failed} failed[/]" : "")}");
        AnsiConsole.MarkupLine(
            $"[grey]{run.RecoveredBytes:N0} of {run.OrphanedBytes:N0} unreferenced bytes identified " +
            $"({(run.OrphanedBytes > 0 ? run.RecoveredBytes * 100.0 / run.OrphanedBytes : 0):F1}%)[/]");

        if (!list)
        {
            AnsiConsole.MarkupLine($"[grey]Written to {Markup.Escape(output)}[/]");
        }

        AnsiConsole.MarkupLine($"[grey]in {elapsed.TotalSeconds:F2}s[/]");
    }

    /// <summary>Running counts for a whole invocation, threaded through the per-file work.</summary>
    private sealed class CarveRun
    {
        public Dictionary<CarvedKind, int> Totals { get; } = [];

        public long OrphanedBytes { get; set; }

        public long RecoveredBytes { get; set; }

        public int Silent { get; set; }

        public int Duplicate { get; set; }

        public int Failed { get; set; }

        public int Recovered => Totals.Values.Sum();
    }
}
