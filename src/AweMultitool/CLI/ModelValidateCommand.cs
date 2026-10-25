// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models.Inspection;

namespace AweMultitool.CLI;

/// <summary>Reports normalized-document structural validation through the existing pixel-free inspection lifetime.</summary>
public static class ModelValidateCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Registers validation without requiring physical units or selecting a writer.</summary>
    /// <returns>The validation subcommand with the existing source selection and metadata formats.</returns>
    public static Command Create()
    {
        var input = new Argument<string>("input") { Description = Strings.GetString("Cli.ModelValidate.Input.Description") };
        var units = ModelInfoCommand.CreateSourceUnitsOption(required: false);
        var shape = ModelInfoCommand.CreateOmtShapeOption();
        var sourceRoot = ModelInfoCommand.CreateSourceRootOption();
        var json = new Option<bool>("--json") { Description = Strings.GetString("Cli.ModelValidate.Json.Description") };
        var command = new Command("validate", Strings.GetString("Cli.ModelValidate.Description"));
        command.Arguments.Add(input);
        command.Options.Add(units);
        command.Options.Add(shape);
        command.Options.Add(sourceRoot);
        command.Options.Add(json);
        var grannyOptions = new GrannyModelCommandOptions(command);
        command.SetAction((parse, token) => ExecuteAsync(parse.GetValue(input)!, parse.GetValue(units),
            parse.GetValue(json), Console.Out, Console.OpenStandardOutput(), Console.Error, parse.GetValue(shape),
            grannyOptions.Capture(parse), parse.GetValue(sourceRoot), token));
        return command;
    }

    /// <summary>Validates the selected normalized document and prints the unchanged Shared metadata and exit conventions.</summary>
    /// <param name="input">The explicitly selected loose model.</param>
    /// <param name="sourceMetersPerUnit">An optional source-unit assumption; absent units remain unknown.</param>
    /// <param name="json">Whether to write UTF-8 JSON instead of text.</param>
    /// <param name="textOutput">The borrowed text output, left open.</param>
    /// <param name="jsonOutput">The borrowed JSON stream, left open.</param>
    /// <param name="error">The borrowed destination for workflow failures.</param>
    /// <param name="omtShapeOrdinal">Optional exact OMT directory occurrence.</param>
    /// <param name="readerOptions">Captured source-relative Granny animation choices.</param>
    /// <param name="sourceRoot">Optional companion folder, or null for the input-folder default.</param>
    /// <param name="cancellationToken">Cancels work and ordinary output; terminal cancellation remains reportable.</param>
    /// <returns>The unchanged Shared exit code, one for workflow/output failure, or 130 for caller cancellation.</returns>
    /// <remarks>Success validates normalized structure, not complete original-byte support, texture decoding or writer fidelity.</remarks>
    internal static async Task<int> ExecuteAsync(string input, double? sourceMetersPerUnit, bool json,
        TextWriter textOutput, Stream jsonOutput, TextWriter error, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions, string? sourceRoot, CancellationToken cancellationToken)
    {
        try
        {
            var result = await ModelWorkflow.ValidateAsync(input, sourceMetersPerUnit, omtShapeOrdinal, readerOptions,
                sourceRoot, cancellationToken).ConfigureAwait(false);
            var outputToken = result.ExitCode == 130 ? CancellationToken.None : cancellationToken;
            if (json)
            {
                using var writer = new Utf8JsonWriter(jsonOutput, new JsonWriterOptions { Indented = true });
                ModelInfoJsonFormatter.Write(writer, result, cancellationToken: outputToken);
                await writer.FlushAsync(outputToken).ConfigureAwait(false);
            }
            else ModelInfoTextFormatter.Write(textOutput, result, cancellationToken: outputToken);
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
