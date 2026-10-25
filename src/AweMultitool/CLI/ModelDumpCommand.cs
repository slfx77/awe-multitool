// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using AweMultitool.Core.Formats.Mesh.Sources;

namespace AweMultitool.CLI;

/// <summary>Writes the normalized model document as Shared JSON while keeping diagnostics on the error channel.</summary>
public static class ModelDumpCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Registers pixel-free document dumping with optional native payloads and existing source-selection choices.</summary>
    /// <returns>The dump command; it requires no writer, output file or assumed physical units.</returns>
    public static Command Create()
    {
        var input = new Argument<string>("input") { Description = Strings.GetString("Cli.ModelDump.Input.Description") };
        var native = new Option<bool>("--native") { Description = Strings.GetString("Cli.ModelDump.Native.Description") };
        var units = ModelInfoCommand.CreateSourceUnitsOption(required: false);
        var shape = ModelInfoCommand.CreateOmtShapeOption();
        var sourceRoot = ModelInfoCommand.CreateSourceRootOption();
        var command = new Command("dump", Strings.GetString("Cli.ModelDump.Description"));
        command.Arguments.Add(input);
        command.Options.Add(native);
        command.Options.Add(units);
        command.Options.Add(shape);
        command.Options.Add(sourceRoot);
        var grannyOptions = new GrannyModelCommandOptions(command);
        command.SetAction((parse, token) => ExecuteAsync(parse.GetValue(input)!, parse.GetValue(native),
            parse.GetValue(units), Console.OpenStandardOutput(), Console.Error, parse.GetValue(shape),
            grannyOptions.Capture(parse), parse.GetValue(sourceRoot), token));
        return command;
    }

    /// <summary>Streams Shared's document schema to the borrowed output and reports terminal failures separately.</summary>
    /// <param name="input">The selected loose model beneath the retained companion root.</param>
    /// <param name="includeNative">Whether the reader should retain full native payloads instead of metadata only.</param>
    /// <param name="sourceMetersPerUnit">Optional physical source units; omission preserves unknown units.</param>
    /// <param name="jsonOutput">The borrowed UTF-8 output, left open on every outcome.</param>
    /// <param name="error">The borrowed error channel for source, serialization and cleanup diagnostics.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal.</param>
    /// <param name="readerOptions">Explicit Granny animation choices scoped to the retained source root.</param>
    /// <param name="sourceRoot">Optional companion folder, or null for the input-folder default.</param>
    /// <param name="cancellationToken">Cancels source mapping, inspection and serialization; terminal reporting remains independent.</param>
    /// <returns>Shared's terminal exit code; a cancellation arriving during diagnostic reporting cannot change it.</returns>
    internal static async Task<int> ExecuteAsync(string input, bool includeNative, double? sourceMetersPerUnit,
        Stream jsonOutput, TextWriter error, int? omtShapeOrdinal, IReadOnlyDictionary<string, string>? readerOptions,
        string? sourceRoot, CancellationToken cancellationToken)
    {
        try
        {
            var result = await ModelWorkflow.DumpAsync(input, jsonOutput, includeNative, sourceMetersPerUnit,
                omtShapeOrdinal, readerOptions, sourceRoot, cancellationToken).ConfigureAwait(false);
            if (result.Reason is { } reason) await error.WriteLineAsync(reason).ConfigureAwait(false);
            if (result.CleanupFailure is { } cleanup) await error.WriteLineAsync(cleanup).ConfigureAwait(false);
            return result.ExitCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 130;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            await error.WriteLineAsync(failure.Message).ConfigureAwait(false);
            return 1;
        }
    }
}
