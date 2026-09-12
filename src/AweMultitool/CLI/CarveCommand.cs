using System.CommandLine;
using System.Diagnostics;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Omt;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>
///     Recovers superseded assets from the unreferenced regions of OMT containers — data the authoring
///     tool released but never cleared.
/// </summary>
public static class CarveCommand
{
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

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var data = File.ReadAllBytes(file);
            if (OmtFile.IsOmt(data))
            {
                CarveFile(file, data, output, list, kind, includeAll, run);
            }
        }

        stopwatch.Stop();
        WriteSummary(run, list, output, stopwatch.Elapsed);
        return run.Failed > 0 ? 1 : 0;
    }

    private static void CarveFile(
        string file, byte[] data, string output, bool list, CarvedKind? kind, bool includeAll,
        CarveRun run)
    {
        IReadOnlyList<CarvedAsset> assets;
        try
        {
            run.OrphanedBytes += MeasureUnreferenced(data);
            assets = OmtCarver.Carve(data);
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
                run.Failed += Write(data, asset, destination);
            }
        }
    }

    /// <summary>
    ///     Writes one recovered asset. Canvases are decoded to PNG so they are viewable; everything else
    ///     is written as the raw payload, which for a wave is already a playable file.
    /// </summary>
    private static int Write(ReadOnlySpan<byte> data, CarvedAsset asset, string destination)
    {
        try
        {
            var bytes = OmtCarver.GetBytes(data, asset);
            var path = ArchiveExtractionPath.Resolve(destination, asset.SuggestedName + asset.Extension);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            if (asset.Kind == CarvedKind.Canvas)
            {
                var image = OmCvDecoder.Decode(bytes, asset.SuggestedName);
                ImageWriter.WritePng(path, image.Width, image.Height, image.Rgba);
            }
            else
            {
                File.WriteAllBytes(path, bytes);
            }

            return 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException)
        {
            AnsiConsole.MarkupLine($"    [red]{Markup.Escape(asset.SuggestedName)}: {Markup.Escape(ex.Message)}[/]");
            return 1;
        }
    }

    /// <summary>Total bytes the directory does not account for, to frame how much was recovered.</summary>
    private static long MeasureUnreferenced(ReadOnlySpan<byte> data)
    {
        var directory = OmtFile.Read(data);
        return OmtCarver.EnumerateUnreferencedRanges(data.Length, directory)
            .Sum(range => (long)(range.End - range.Start));
    }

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