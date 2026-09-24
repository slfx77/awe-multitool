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
        var input = new Argument<string>("input") { Description = "An ASE file or selected OMT shape; directory and archive batches are not yet supported by this route" };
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
        var command = new Command("convert", "Convert models through the shared GLB or Blender writer");
        command.Arguments.Add(input);
        command.Arguments.Add(output);
        command.Options.Add(format);
        command.Options.Add(scale);
        command.Options.Add(overwrite);
        command.Options.Add(units);
        command.Options.Add(shape);
        command.SetAction((parse, token) => ExecuteAsync(parse.GetValue(input)!, parse.GetValue(output)!,
            parse.GetValue(format)!, parse.GetValue(scale), parse.GetValue(overwrite), parse.GetValue(units),
            Console.Out, Console.Error, parse.GetValue(shape), token));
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
    internal static async Task<int> ExecuteAsync(string input, string output, string format, double scale, bool overwrite,
        double? sourceMetersPerUnit, TextWriter standardOutput, TextWriter error, int? omtShapeOrdinal, CancellationToken cancellationToken)
    {
        try
        {
            var result = await ModelWorkflow.ConvertAsync(input, output, format, scale, overwrite,
                sourceMetersPerUnit, omtShapeOrdinal, cancellationToken).ConfigureAwait(false);
            ModelConvertTextFormatter.Write(standardOutput, result,
                result.ExitCode == 130 ? CancellationToken.None : cancellationToken);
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
