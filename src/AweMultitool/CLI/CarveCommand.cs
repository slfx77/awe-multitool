using System.Globalization;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using System.Diagnostics;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>
///     Recovers superseded assets from the unreferenced regions of OMT containers — data the authoring
///     tool released but never cleared.
/// </summary>
public static class CarveCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Creates the existing carving command and its input, filtering and output options.</summary>
    /// <returns>A portable command that retains its established arguments and defaults.</returns>
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = Strings.GetString("Cli.Carve.Input.Description")
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = Strings.GetString("Cli.Carve.Output.Description"),
            DefaultValueFactory = _ => "TestOutput/carved"
        };
        var listOption = new Option<bool>("-l", "--list")
        {
            Description = Strings.GetString("Cli.Carve.List.Description")
        };
        var kindOption = new Option<CarvedKind?>("-k", "--kind")
        {
            Description = Strings.GetString("Cli.Carve.Kind.Description")
        };
        var silentOption = new Option<bool>("-a", "--all")
        {
            Description = Strings.GetString("Cli.Carve.Silent.Description")
        };

        var command = new Command("carve", Strings.GetString("Cli.Carve.Description"));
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
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Carve.ErrorNotFound"), Markup.Escape(input)));
            return 1;
        }

        var stopwatch = Stopwatch.StartNew();
        var run = new CarveRun();
        var destinations = list ? null : CarveExportDestinations.PlanFiles(files, output, cancellationToken);

        Span<byte> header = stackalloc byte[8];
        for (var index = 0; index < files.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = files[index];
            using var source = File.OpenRead(file);
            var read = source.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            source.Position = 0;
            cancellationToken.ThrowIfCancellationRequested();
            if (OmtFile.IsOmt(header[..read]))
            {
                CarveFile(file, source, destinations?[index], list, kind, includeAll, run, cancellationToken);
            }
        }

        stopwatch.Stop();
        WriteSummary(run, list, output, stopwatch.Elapsed);
        return run.Failed > 0 ? 1 : 0;
    }

    /// <summary>Applies the existing candidate filters and failure counts to one borrowed container.</summary>
    /// <param name="file">The source filename used for reporting and its output subdirectory.</param>
    /// <param name="source">The open container, retained until every item finishes.</param>
    /// <param name="destination">The captured collision-safe flat destination, or null for list-only reporting.</param>
    /// <param name="list">Whether output is disabled.</param>
    /// <param name="kind">Optional kind filter applied before duplicate and silence counts.</param>
    /// <param name="includeAll">Whether all candidates are reported.</param>
    /// <param name="run">The invocation's existing cumulative results.</param>
    /// <param name="cancellationToken">Cancels recovery and export without converting cancellation into item failure.</param>
    private static void CarveFile(
        string file, FileStream source, string? destination, bool list, CarvedKind? kind, bool includeAll,
        CarveRun run, CancellationToken cancellationToken)
    {
        CarveContainerResult scanned;
        try
        {
            scanned = CarveContainerScan.Scan(source, kind, includeAll,
                measured: bytes => run.OrphanedBytes += bytes, cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            run.Failed++;
            AnsiConsole.MarkupLine(
                $"[red]{Markup.Escape(Path.GetFileName(file))}: {Markup.Escape(ex.Message)}[/]");
            return;
        }

        var assets = scanned.Assets;
        run.Duplicate += scanned.DuplicateCount;
        run.Silent += scanned.SilentCount;

        if (assets.Count == 0)
        {
            return;
        }

        AnsiConsole.MarkupLine(
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Carve.Recovered"), Markup.Escape(Path.GetFileName(file)), assets.Count));

        if (list)
        {
            foreach (var asset in assets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReportAsset(asset, run);
            }
            return;
        }

        Write(source, assets, destination!, run, cancellationToken);
    }

    /// <summary>Counts and reports one original finding before its optional publication, retaining the command's ordering.</summary>
    /// <param name="asset">The captured recovery occurrence, including duplicate and silence evidence.</param>
    /// <param name="run">The invocation's original counters.</param>
    private static void ReportAsset(CarvedAsset asset, CarveRun run)
    {
        run.Totals[asset.Kind] = run.Totals.GetValueOrDefault(asset.Kind) + 1;
        run.RecoveredBytes += asset.Length;
        var origin = asset.Origin == CarvedOrigin.FreeBlock ? Strings.GetString("Cli.Carve.FreeBlock") : Strings.GetString("Cli.Carve.Gap");
        var tags = string.Concat(
            asset.IsDuplicate ? Strings.GetString("Cli.Carve.Duplicate") : "",
            asset.IsSilent ? Strings.GetString("Cli.Carve.Silent") : "");
        AnsiConsole.MarkupLine(
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Carve.Bytes"), asset.Kind, asset.Offset, asset.Length, origin, Markup.Escape(asset.Description), tags));
    }

    /// <summary>Runs original-order recovered exports through Shared while the scanned container remains open.</summary>
    /// <param name="source">The retained container handle, borrowed until every admitted item and observer completes.</param>
    /// <param name="assets">The exact recovered extents and established suggested names in scan order.</param>
    /// <param name="destination">The per-container output directory.</param>
    /// <param name="run">The invocation's counters, updated only by synchronous ordered observers.</param>
    /// <param name="cancellationToken">Cancels shared execution, decoding and publication; complete outputs remain.</param>
    /// <remarks>The existing exporter still writes canvases as PNG and other kinds verbatim. Only its original four
    /// command failure categories become item results; unsupported formats and cancellation remain terminal.</remarks>
    private static void Write(FileStream source, IReadOnlyList<CarvedAsset> assets, string destination,
        CarveRun run, CancellationToken cancellationToken)
    {
        var plan = new SequentialOperationRequest<CarvedAssetExportRequest, OperationAttempt<bool>>(
            assets.Select(asset => new CarvedAssetExportRequest(source.SafeFileHandle, asset, destination)),
            starting: (_, item) => ReportAsset(item.Asset, run),
            completed: item => ReportExportOutcome(item, run));
        CarvedAssetExportOperation.CreateCommandLineBatch().ExecuteAsync(plan, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>Reports an expected item failure before the shared runner starts the next original occurrence.</summary>
    /// <param name="item">The confirmed result with its exact input occurrence and original failure.</param>
    /// <param name="run">The invocation's existing failure count.</param>
    private static void ReportExportOutcome(
        SequentialOperationItemResult<CarvedAssetExportRequest, OperationAttempt<bool>> item, CarveRun run)
    {
        if (item.Result.Failure is not { } failure) return;
        run.Failed++;
        AnsiConsole.MarkupLine($"    [red]{Markup.Escape(item.Input.Asset.SuggestedName)}: {Markup.Escape(failure.Message)}[/]");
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
            reasons.Add(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Carve.DuplicatedALiveChunk"), run.Duplicate));
        }

        if (run.Silent > 0)
        {
            reasons.Add(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Carve.Silent2"), run.Silent));
        }

        var skipped = reasons.Count > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Carve.Skipped"), string.Join(", ", reasons)) : "";

        if (run.Recovered == 0)
        {
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Carve.NoUniqueContentFound"), skipped));
            return;
        }

        var breakdown = string.Join(", ", run.Totals
            .OrderBy(pair => pair.Key.ToString(), StringComparer.Ordinal)
            .Select(pair => $"{pair.Value} {pair.Key.ToString().ToLowerInvariant()}"));

        AnsiConsole.MarkupLine(
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Carve.RecoveredUniqueAssetS"), run.Recovered, breakdown, skipped, (run.Failed > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Carve.Failed"), run.Failed) : "")));
        AnsiConsole.MarkupLine(
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Carve.OfUnreferencedBytesIdentified"), run.RecoveredBytes, run.OrphanedBytes, (run.OrphanedBytes > 0 ? run.RecoveredBytes * 100.0 / run.OrphanedBytes : 0)));

        if (!list)
        {
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Carve.WrittenTo"), Markup.Escape(output)));
        }

        AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Carve.InS"), elapsed.TotalSeconds));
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
