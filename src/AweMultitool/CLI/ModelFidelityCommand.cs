// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models.Inspection;

namespace AweMultitool.CLI;

/// <summary>Resolves one model writer's admission through the existing source-owned inspection operation.</summary>
public static class ModelFidelityCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Registers a selected writer and explicit source units without accepting a model output path.</summary>
    /// <returns>The fidelity subcommand using existing source selection and shared report formats.</returns>
    public static Command Create()
    {
        var input = new Argument<string>("input") { Description = Strings.GetString("Cli.ModelFidelity.Input.Description") };
        var format = new Option<string>("--format")
        {
            Description = Strings.GetString("Cli.ModelFidelity.Format.Description"),
            Required = true,
            Arity = ArgumentArity.ExactlyOne
        };
        format.AcceptOnlyFromAmong("glb", "blend");
        var scale = new Option<double>("--scale")
        {
            Description = Strings.GetString("Cli.ModelFidelity.Scale.Description"),
            DefaultValueFactory = _ => 1d,
            Arity = ArgumentArity.ExactlyOne,
            CustomParser = result => ModelInfoCommand.ParsePositiveNumber(result, "--scale")
        };
        var units = ModelInfoCommand.CreateSourceUnitsOption(required: true);
        var shape = ModelInfoCommand.CreateOmtShapeOption();
        var sourceRoot = ModelInfoCommand.CreateSourceRootOption();
        var json = new Option<bool>("--json") { Description = Strings.GetString("Cli.ModelFidelity.Json.Description") };
        var command = new Command("fidelity", Strings.GetString("Cli.ModelFidelity.Description"));
        command.Arguments.Add(input);
        command.Options.Add(format);
        command.Options.Add(scale);
        command.Options.Add(units);
        command.Options.Add(shape);
        command.Options.Add(sourceRoot);
        command.Options.Add(json);
        var grannyOptions = new GrannyModelCommandOptions(command);
        command.SetAction((parse, token) => ExecuteAsync(parse.GetValue(input)!, parse.GetValue(format)!,
            parse.GetValue(scale), parse.GetValue(units), parse.GetValue(json), Console.Out,
            Console.OpenStandardOutput(), Console.Error, parse.GetValue(shape), grannyOptions.Capture(parse),
            parse.GetValue(sourceRoot), token));
        return command;
    }

    /// <summary>Resolves the selected writer and prints the existing complete text or JSON inspection report.</summary>
    /// <param name="input">The explicitly selected loose model.</param>
    /// <param name="format">The registered GLB or Blender writer identifier.</param>
    /// <param name="scale">The positive multiplier after physical source-unit conversion.</param>
    /// <param name="sourceMetersPerUnit">The explicit source-unit assumption.</param>
    /// <param name="json">Whether to write UTF-8 JSON instead of text.</param>
    /// <param name="textOutput">The borrowed text output, left open.</param>
    /// <param name="jsonOutput">The borrowed JSON stream, left open.</param>
    /// <param name="error">The borrowed destination for workflow failures.</param>
    /// <param name="omtShapeOrdinal">Optional exact OMT directory occurrence.</param>
    /// <param name="readerOptions">Captured source-relative Granny animation choices.</param>
    /// <param name="sourceRoot">Optional companion folder, or null for the input-folder default.</param>
    /// <param name="cancellationToken">Cancels work and ordinary output; terminal cancellation remains reportable.</param>
    /// <returns>The unchanged Shared exit code, one for workflow/output failure, or 130 for caller cancellation.</returns>
    internal static async Task<int> ExecuteAsync(string input, string format, double scale, double? sourceMetersPerUnit,
        bool json, TextWriter textOutput, Stream jsonOutput, TextWriter error, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions, string? sourceRoot, CancellationToken cancellationToken)
    {
        try
        {
            var result = await ModelWorkflow.FidelityAsync(input, format, scale, sourceMetersPerUnit, omtShapeOrdinal,
                readerOptions, sourceRoot, cancellationToken).ConfigureAwait(false);
            var outputToken = result.ExitCode == 130 ? CancellationToken.None : cancellationToken;
            if (json)
            {
                using var writer = new Utf8JsonWriter(jsonOutput, new JsonWriterOptions { Indented = true });
                ModelInfoJsonFormatter.Write(writer, result, verbose: true, outputToken);
                await writer.FlushAsync(outputToken).ConfigureAwait(false);
            }
            else ModelInfoTextFormatter.Write(textOutput, result, verbose: true, outputToken);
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
