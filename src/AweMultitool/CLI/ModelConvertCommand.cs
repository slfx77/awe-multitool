// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.CLI;

/// <summary>Exposes planned model conversion while keeping source, writer and job ownership in the workflow.</summary>
public static class ModelConvertCommand
{
    /// <summary>Registers conversion with explicit physical units and the shared writer names.</summary>
    /// <returns>The conversion subcommand; existing outputs are skipped unless overwrite is requested.</returns>
    public static Command Create()
    {
        var input = new Argument<string>("input") { Description = "An ASE, Granny 1/2 file, selected OMT shape, or folder scanned recursively; folder batches expand all original OMT shapes" };
        var output = new Argument<string>("output_path") { Description = "Output directory, or an exact matching-format filename for one input file" };
        var format = new Option<string>("--format")
        {
            Description = "Shared output writer",
            DefaultValueFactory = _ => "glb"
        };
        format.AcceptOnlyFromAmong("glb", "blend");
        var scale = new Option<double>("--scale")
        {
            Description = "Finite positive multiplier applied after conversion from declared source units to meters",
            DefaultValueFactory = _ => 1d,
            Arity = ArgumentArity.ExactlyOne,
            CustomParser = result => ModelInfoCommand.ParsePositiveNumber(result, "--scale")
        };
        var overwrite = new Option<bool>("--overwrite") { Description = "Replace existing model outputs; reports are never overwritten" };
        var units = ModelInfoCommand.CreateSourceUnitsOption(required: true);
        var shape = ModelInfoCommand.CreateOmtShapeOption();
        var sourceRoot = ModelInfoCommand.CreateSourceRootOption();
        var archive = new Option<bool>("--archive")
        {
            Description = "Discover models in an OMT container, InstallShield cabinet or disc image; expand all original OMT shapes"
        };
        var json = new Option<bool>("--json") { Description = "Write the detailed shared conversion report as JSON to standard output" };
        var report = new Option<string>("--report")
        {
            Description = "Write an independent detailed JSON report file; existing reports are never overwritten",
            Arity = ArgumentArity.ExactlyOne
        };
        var command = new Command("convert", "Convert models through the shared GLB or Blender writer");
        command.Arguments.Add(input);
        command.Arguments.Add(output);
        command.Options.Add(format);
        command.Options.Add(scale);
        command.Options.Add(overwrite);
        command.Options.Add(units);
        command.Options.Add(shape);
        command.Options.Add(sourceRoot);
        command.Options.Add(archive);
        command.Options.Add(json);
        command.Options.Add(report);
        var grannyOptions = new GrannyModelCommandOptions(command);
        command.Validators.Add(result =>
        {
            if (result.GetValue(archive) && (result.GetValue(shape) is not null || result.GetValue(sourceRoot) is not null))
                result.AddError("--archive owns its companions and expands every shape; it cannot be combined with --source-root or --omt-shape-ordinal.");
            var reportResult = result.GetResult(report);
            if (reportResult is not { Implicit: false }) return;
            if (reportResult.Tokens.Count != 1 || string.IsNullOrWhiteSpace(reportResult.Tokens[0].Value) ||
                command.Options.Any(option => option.Name == reportResult.Tokens[0].Value ||
                    option.Aliases.Contains(reportResult.Tokens[0].Value, StringComparer.Ordinal)))
                result.AddError("--report requires a JSON report filename; use ./ for a filename matching an option.");
        });
        command.SetAction((parse, token) => ExecuteAsync(parse.GetValue(input)!, parse.GetValue(output)!,
            parse.GetValue(format)!, parse.GetValue(scale), parse.GetValue(overwrite), parse.GetValue(units),
            Console.Out, Console.Error, parse.GetValue(shape), grannyOptions.Capture(parse), parse.GetValue(sourceRoot),
            parse.GetValue(report), parse.GetValue(json) ? Console.OpenStandardOutput() : null, parse.GetValue(archive), token));
        return command;
    }

    /// <summary>Delegates conversion and prints shared per-item, fidelity and report accounting.</summary>
    /// <param name="input">The source model file; the workflow owns its input and companion lifetime.</param>
    /// <param name="output">The requested directory or exact output filename.</param>
    /// <param name="format">The registered GLB or Blender writer identifier.</param>
    /// <param name="scale">The finite positive multiplier applied after physical unit conversion.</param>
    /// <param name="overwrite">Whether the workflow may replace model outputs.</param>
    /// <param name="sourceMetersPerUnit">The explicit meters per source unit required by the current AWE adapters.</param>
    /// <param name="standardOutput">The borrowed result destination, left open.</param>
    /// <param name="error">The borrowed destination for failures outside a conversion result.</param>
    /// <param name="cancellationToken">Cancels work and normal output; a returned canceled batch remains reportable.</param>
    /// <returns>The shared exit code, one for an output or workflow failure, or 130 for requested cancellation.</returns>
    internal static Task<int> ExecuteAsync(string input, string output, string format, double scale, bool overwrite,
        double? sourceMetersPerUnit, TextWriter standardOutput, TextWriter error, CancellationToken cancellationToken) =>
        ExecuteAsync(input, output, format, scale, overwrite, sourceMetersPerUnit, standardOutput, error, null, cancellationToken);

    /// <summary>Converts a selected original OMT shape through the existing shared job and reporting implementation.</summary>
    internal static Task<int> ExecuteAsync(string input, string output, string format, double scale, bool overwrite,
        double? sourceMetersPerUnit, TextWriter standardOutput, TextWriter error, int? omtShapeOrdinal, CancellationToken cancellationToken) =>
        ExecuteAsync(input, output, format, scale, overwrite, sourceMetersPerUnit, standardOutput, error,
            omtShapeOrdinal, null, cancellationToken);

    /// <summary>Converts an original model with explicit reader choices through the common source-owned job.</summary>
    /// <param name="input">The existing loose model input whose containing folder owns companion resolution.</param>
    /// <param name="output">The exact output file or directory selected by the caller.</param>
    /// <param name="format">The registered shared writer identifier.</param>
    /// <param name="scale">A finite positive multiplier after source units are converted to meters.</param>
    /// <param name="overwrite">Whether existing outputs may be replaced.</param>
    /// <param name="sourceMetersPerUnit">The explicit physical source-unit assumption.</param>
    /// <param name="standardOutput">The borrowed destination for unchanged shared conversion accounting.</param>
    /// <param name="error">The borrowed destination for workflow failures.</param>
    /// <param name="omtShapeOrdinal">An optional exact OMT directory occurrence.</param>
    /// <param name="readerOptions">Captured reader choices; unrelated readers reject inapplicable options.</param>
    /// <param name="cancellationToken">Cancels source reads, conversion and normal output.</param>
    /// <returns>The shared exit code, one for workflow failure, or 130 for requested cancellation.</returns>
    internal static Task<int> ExecuteAsync(string input, string output, string format, double scale, bool overwrite,
        double? sourceMetersPerUnit, TextWriter standardOutput, TextWriter error, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions, CancellationToken cancellationToken) =>
        ExecuteAsync(input, output, format, scale, overwrite, sourceMetersPerUnit, standardOutput, error,
            omtShapeOrdinal, readerOptions, null, cancellationToken);

    /// <summary>Converts one original model and its companions under an optional explicit source-folder owner.</summary>
    /// <param name="input">The explicitly selected loose model inside the retained source root.</param>
    /// <param name="output">The exact output file or directory.</param>
    /// <param name="format">The registered shared writer identifier.</param>
    /// <param name="scale">A finite positive multiplier after source units are converted to meters.</param>
    /// <param name="overwrite">Whether existing outputs may be replaced.</param>
    /// <param name="sourceMetersPerUnit">The explicit physical source-unit assumption.</param>
    /// <param name="standardOutput">The borrowed destination for unchanged shared conversion accounting.</param>
    /// <param name="error">The borrowed destination for workflow failures.</param>
    /// <param name="omtShapeOrdinal">An optional exact OMT directory occurrence.</param>
    /// <param name="readerOptions">Explicit source-relative reader choices, interpreted within the retained folder.</param>
    /// <param name="sourceRoot">An explicit folder containing the model and companions, or null for the model's containing folder.</param>
    /// <param name="cancellationToken">Cancels source reads, conversion and normal output.</param>
    /// <returns>The shared exit code, one for workflow failure, or 130 for requested cancellation.</returns>
    internal static Task<int> ExecuteAsync(string input, string output, string format, double scale, bool overwrite,
        double? sourceMetersPerUnit, TextWriter standardOutput, TextWriter error, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions, string? sourceRoot, CancellationToken cancellationToken) =>
        ExecuteAsync(input, output, format, scale, overwrite, sourceMetersPerUnit, standardOutput, error,
            omtShapeOrdinal, readerOptions, sourceRoot, null, null, cancellationToken);

    /// <summary>Converts a named model or folder batch with independent reports using the shared JSON schema.</summary>
    /// <param name="input">The selected loose model or recursive input folder inside the retained source root.</param>
    /// <param name="output">The exact model output file or directory.</param>
    /// <param name="format">The registered Shared writer identifier.</param>
    /// <param name="scale">A positive multiplier applied after source units are converted to meters.</param>
    /// <param name="overwrite">Whether existing model outputs may be replaced; reports are never overwritten.</param>
    /// <param name="sourceMetersPerUnit">The explicit physical source-unit assumption.</param>
    /// <param name="standardOutput">The borrowed text destination, used only when JSON output is absent.</param>
    /// <param name="error">The borrowed destination for workflow failures and JSON-mode report paths and failures.</param>
    /// <param name="omtShapeOrdinal">An optional exact OMT directory occurrence.</param>
    /// <param name="readerOptions">Explicit source-relative reader choices within the retained folder.</param>
    /// <param name="sourceRoot">An explicit companion folder, or null for the model's containing folder.</param>
    /// <param name="reportPath">An optional independent JSON report filename governed by Shared collision handling.</param>
    /// <param name="jsonOutput">The borrowed JSON destination, left open; null preserves the existing text output.</param>
    /// <param name="cancellationToken">Cancels source reads and conversion; terminal reports remain reportable.</param>
    /// <returns>The unchanged shared exit code, one for workflow failure, or 130 for requested cancellation.</returns>
    internal static Task<int> ExecuteAsync(string input, string output, string format, double scale, bool overwrite,
        double? sourceMetersPerUnit, TextWriter standardOutput, TextWriter error, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions, string? sourceRoot, string? reportPath, Stream? jsonOutput,
        CancellationToken cancellationToken) =>
        ExecuteAsync(input, output, format, scale, overwrite, sourceMetersPerUnit, standardOutput, error,
            omtShapeOrdinal, readerOptions, sourceRoot, reportPath, jsonOutput, false, cancellationToken);

    /// <summary>Admits explicit archive discovery without changing named-file selection or shared result formatting.</summary>
    /// <param name="input">The model, folder, or explicitly declared archive source.</param>
    /// <param name="output">The model output file or directory.</param>
    /// <param name="format">The registered Shared writer identifier.</param>
    /// <param name="scale">The finite positive output multiplier after source-unit conversion.</param>
    /// <param name="overwrite">Whether existing model outputs may be replaced.</param>
    /// <param name="sourceMetersPerUnit">The explicit physical source-unit assumption.</param>
    /// <param name="standardOutput">The borrowed text result stream.</param>
    /// <param name="error">The borrowed failure/report-status stream.</param>
    /// <param name="omtShapeOrdinal">An optional named-container shape, incompatible with archive mode.</param>
    /// <param name="readerOptions">Captured Granny reader choices.</param>
    /// <param name="sourceRoot">An optional loose-file companion root, incompatible with archive mode.</param>
    /// <param name="reportPath">An optional independent JSON report filename.</param>
    /// <param name="jsonOutput">An optional borrowed JSON result stream.</param>
    /// <param name="archive">Whether the input is explicitly an archive whose model records are discovered.</param>
    /// <param name="cancellationToken">Cancels discovery and conversion.</param>
    /// <returns>The unchanged shared conversion or workflow exit code.</returns>
    internal static async Task<int> ExecuteAsync(string input, string output, string format, double scale, bool overwrite,
        double? sourceMetersPerUnit, TextWriter standardOutput, TextWriter error, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions, string? sourceRoot, string? reportPath, Stream? jsonOutput,
        bool archive,
        CancellationToken cancellationToken)
    {
        try
        {
            if (archive && (sourceRoot is not null || omtShapeOrdinal is not null))
                throw new ArgumentException("--archive cannot be combined with --source-root or --omt-shape-ordinal.");
            var result = archive
                ? await ModelWorkflow.ConvertArchiveAsync(input, output, format, scale, overwrite,
                    sourceMetersPerUnit, readerOptions, reportPath, jsonOutput, cancellationToken).ConfigureAwait(false)
                : await ModelWorkflow.ConvertAsync(input, output, format, scale, overwrite,
                    sourceMetersPerUnit, omtShapeOrdinal, readerOptions, sourceRoot, reportPath, jsonOutput,
                    cancellationToken).ConfigureAwait(false);
            if (jsonOutput is null)
                ModelConvertTextFormatter.Write(standardOutput, result,
                    result.ExitCode == 130 ? CancellationToken.None : cancellationToken);
            else
            {
                if (result.ReportPath is { } publishedReportPath)
                    await error.WriteLineAsync("report: " + publishedReportPath).ConfigureAwait(false);
                if (result.ReportFailure is { } reportFailure)
                    await error.WriteLineAsync(reportFailure).ConfigureAwait(false);
            }
            return result.ExitCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 130;
        }
        catch (ModelSourceRetirementException failure)
        {
            try { await failure.RetainedInputOwner.DisposeAsync().ConfigureAwait(false); }
            catch (Exception retryFailure)
            {
                // Preserve an actionable owner for in-process callers; never drop it into the ordinary exit-code path.
                throw new ModelSourceRetirementException("Archive model input retirement remains incomplete.",
                    failure.RetainedInputOwner, retryFailure, failure);
            }
            await error.WriteLineAsync(failure.ToString()).ConfigureAwait(false);
            return 1;
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            await error.WriteLineAsync(failure.Message).ConfigureAwait(false);
            return 1;
        }
    }
}
