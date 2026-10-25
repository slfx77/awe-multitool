// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models.Inspection;

namespace AweMultitool.CLI;

/// <summary>Exposes the model inspection workflow through a thin text or JSON command.</summary>
public static class ModelInfoCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Registers inspection without requiring an assumed physical scale or decoding texture pixels.</summary>
    /// <returns>The model info subcommand; source ownership remains with <see cref="ModelWorkflow"/>.</returns>
    public static Command Create()
    {
        var input = new Argument<string>("input") { Description = Strings.GetString("Cli.ModelInfo.Input.Description") };
        var units = CreateSourceUnitsOption(required: false);
        var shape = CreateOmtShapeOption();
        var sourceRoot = CreateSourceRootOption();
        var json = new Option<bool>("--json") { Description = Strings.GetString("Cli.ModelInfo.Json.Description") };
        var verbose = new Option<bool>("-v", "--verbose") { Description = Strings.GetString("Cli.ModelInfo.Verbose.Description") };
        var command = new Command("info", Strings.GetString("Cli.ModelInfo.Description"));
        command.Arguments.Add(input);
        command.Options.Add(units);
        command.Options.Add(shape);
        command.Options.Add(sourceRoot);
        command.Options.Add(json);
        command.Options.Add(verbose);
        var grannyOptions = new GrannyModelCommandOptions(command);
        command.SetAction((parse, token) => ExecuteAsync(parse.GetValue(input)!, parse.GetValue(units),
            parse.GetValue(json), parse.GetValue(verbose), Console.Out, Console.OpenStandardOutput(), Console.Error,
            parse.GetValue(shape), grannyOptions.Capture(parse), parse.GetValue(sourceRoot), token));
        return command;
    }

    /// <summary>Creates the explicit unit declaration shared by inspection and conversion.</summary>
    /// <param name="required">Whether an invocation must supply the declaration.</param>
    /// <returns>A nullable positive invariant number; omitted optional declarations stay unknown.</returns>
    internal static Option<double?> CreateSourceUnitsOption(bool required) => new("--source-meters-per-unit")
    {
        Description = Strings.GetString("Cli.ModelInfo.ExplicitMetersPerSourceUnitCurrentAWE"),
        Required = required,
        Arity = ArgumentArity.ExactlyOne,
        CustomParser = result => ParsePositiveNumber(result, "--source-meters-per-unit")
    };

    /// <summary>Creates the optional retained folder boundary shared by inspection and conversion.</summary>
    /// <returns>An optional folder path; omission retains the selected model's containing folder.</returns>
    /// <remarks>The workflow validates that the root contains the one selected model. This option does not select a batch.</remarks>
    internal static Option<string> CreateSourceRootOption() => new("--source-root")
    {
        Description = Strings.GetString("Cli.ModelInfo.FolderContainingTheSelectedModelAndCompanions"),
        Arity = ArgumentArity.ExactlyOne
    };

    /// <summary>Creates an exact original OMT occurrence selector shared by info and convert.</summary>
    internal static Option<int?> CreateOmtShapeOption() => new("--omt-shape-ordinal")
    {
        Description = Strings.GetString("Cli.ModelInfo.ZeroBasedOriginalOMTDirectoryEntryOrdinal"),
        Arity = ArgumentArity.ExactlyOne,
        CustomParser = result =>
        {
            if (result.Tokens.Count == 1 && int.TryParse(result.Tokens[0].Value, NumberStyles.None,
                CultureInfo.InvariantCulture, out var ordinal)) return ordinal;
            result.AddError(Strings.GetString("Cli.ModelInfo.OmtShapeOrdinalRequiresANonnegativeDirectory"));
            return null;
        }
    };

    /// <summary>Parses a finite positive CLI number without depending on the current display language.</summary>
    /// <param name="result">The single numeric argument supplied to an option.</param>
    /// <param name="optionName">The stable option spelling used in a usage diagnostic.</param>
    /// <returns>The accepted number, or zero after recording a parse error that prevents execution.</returns>
    internal static double ParsePositiveNumber(ArgumentResult result, string optionName)
    {
        if (result.Tokens.Count == 1 && double.TryParse(result.Tokens[0].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) && value > 0)
            return value;
        result.AddError(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.ModelInfo.RequiresAFinitePositiveNumberUsingA"), optionName));
        return 0;
    }

    /// <summary>Runs inspection and writes its authoritative result without owning console channels.</summary>
    /// <param name="input">The explicitly named model file.</param>
    /// <param name="sourceMetersPerUnit">The caller's physical scale declaration, or null for unknown units.</param>
    /// <param name="json">Whether to write UTF-8 JSON instead of text.</param>
    /// <param name="verbose">Whether to include detailed metadata and fidelity evidence.</param>
    /// <param name="textOutput">The borrowed human-readable output destination.</param>
    /// <param name="jsonOutput">The borrowed UTF-8 output stream, left open.</param>
    /// <param name="error">The borrowed destination for failures outside an inspection result.</param>
    /// <param name="cancellationToken">Cancels inspection and normal output; a returned cancellation result remains reportable.</param>
    /// <returns>The shared result exit code, one for an output or workflow failure, or 130 for cancellation.</returns>
    internal static Task<int> ExecuteAsync(string input, double? sourceMetersPerUnit, bool json, bool verbose,
        TextWriter textOutput, Stream jsonOutput, TextWriter error, CancellationToken cancellationToken) =>
        ExecuteAsync(input, sourceMetersPerUnit, json, verbose, textOutput, jsonOutput, error, null, cancellationToken);

    /// <summary>Inspects an optional exact OMT shape and prints the unchanged shared schema and exit codes.</summary>
    internal static Task<int> ExecuteAsync(string input, double? sourceMetersPerUnit, bool json, bool verbose,
        TextWriter textOutput, Stream jsonOutput, TextWriter error, int? omtShapeOrdinal, CancellationToken cancellationToken) =>
        ExecuteAsync(input, sourceMetersPerUnit, json, verbose, textOutput, jsonOutput, error, omtShapeOrdinal, null, cancellationToken);

    /// <summary>Inspects one original model under an explicitly retained folder while preserving shared output and failure conventions.</summary>
    /// <param name="input">The explicitly selected loose model inside the retained source root.</param>
    /// <param name="sourceMetersPerUnit">The physical source-unit assumption, or null when unknown.</param>
    /// <param name="json">Whether to write the invariant JSON schema instead of text.</param>
    /// <param name="verbose">Whether output includes detailed source and writer accounting.</param>
    /// <param name="textOutput">The borrowed text destination, left open.</param>
    /// <param name="jsonOutput">The borrowed UTF-8 JSON destination, left open.</param>
    /// <param name="error">The borrowed destination for workflow failures.</param>
    /// <param name="omtShapeOrdinal">An optional exact OMT directory occurrence.</param>
    /// <param name="sourceRoot">An explicit folder containing the model and companions, or null for the model's containing folder.</param>
    /// <param name="cancellationToken">Cancels inspection and normal output.</param>
    /// <returns>The shared exit code, one for workflow failure, or 130 for requested cancellation.</returns>
    internal static Task<int> ExecuteAsync(string input, double? sourceMetersPerUnit, bool json, bool verbose,
        TextWriter textOutput, Stream jsonOutput, TextWriter error, int? omtShapeOrdinal, string? sourceRoot,
        CancellationToken cancellationToken) =>
        ExecuteAsync(input, sourceMetersPerUnit, json, verbose, textOutput, jsonOutput, error, omtShapeOrdinal,
            null, sourceRoot, cancellationToken);

    /// <summary>Inspects one model with explicit reader choices under the retained companion folder.</summary>
    /// <param name="input">The explicitly selected loose model inside the retained source root.</param>
    /// <param name="sourceMetersPerUnit">The physical source-unit assumption, or null when unknown.</param>
    /// <param name="json">Whether to write the invariant JSON schema instead of text.</param>
    /// <param name="verbose">Whether output includes detailed source and writer accounting.</param>
    /// <param name="textOutput">The borrowed text destination, left open.</param>
    /// <param name="jsonOutput">The borrowed UTF-8 JSON destination, left open.</param>
    /// <param name="error">The borrowed destination for workflow failures.</param>
    /// <param name="omtShapeOrdinal">An optional exact OMT directory occurrence.</param>
    /// <param name="readerOptions">Explicit source-relative reader choices, interpreted within the retained folder.</param>
    /// <param name="sourceRoot">An explicit companion folder, or null for the model's containing folder.</param>
    /// <param name="cancellationToken">Cancels inspection and normal output.</param>
    /// <returns>The shared exit code, one for workflow failure, or 130 for requested cancellation.</returns>
    internal static async Task<int> ExecuteAsync(string input, double? sourceMetersPerUnit, bool json, bool verbose,
        TextWriter textOutput, Stream jsonOutput, TextWriter error, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions, string? sourceRoot,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await ModelWorkflow.InfoAsync(input, sourceMetersPerUnit, omtShapeOrdinal, readerOptions,
                sourceRoot, cancellationToken).ConfigureAwait(false);
            var outputToken = result.ExitCode == 130 ? CancellationToken.None : cancellationToken;
            if (json)
            {
                using var writer = new Utf8JsonWriter(jsonOutput, new JsonWriterOptions { Indented = true });
                ModelInfoJsonFormatter.Write(writer, result, verbose, outputToken);
                await writer.FlushAsync(outputToken).ConfigureAwait(false);
            }
            else
            {
                ModelInfoTextFormatter.Write(textOutput, result, verbose, outputToken);
            }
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
