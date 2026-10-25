// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Media.Blender.Operations;

namespace AweMultitool.CLI;

/// <summary>Prepares a portable Blender import package through Shared without finding or launching Blender.</summary>
public static class ModelPackageCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Registers one original model, an exact ZIP destination and the existing source-selection options.</summary>
    /// <returns>The package command with explicit units, scale one and no replacement by default.</returns>
    public static Command Create()
    {
        var input = new Argument<string>("input") { Description = Strings.GetString("Cli.ModelPackage.Input.Description") };
        var output = new Argument<string>("output_path") { Description = Strings.GetString("Cli.ModelPackage.Output.Description") };
        var scale = new Option<double>("--scale")
        {
            Description = Strings.GetString("Cli.ModelPackage.Scale.Description"),
            DefaultValueFactory = _ => 1d,
            Arity = ArgumentArity.ExactlyOne,
            CustomParser = result => ModelInfoCommand.ParsePositiveNumber(result, "--scale")
        };
        var overwrite = new Option<bool>("--overwrite") { Description = Strings.GetString("Cli.ModelPackage.Overwrite.Description") };
        var units = ModelInfoCommand.CreateSourceUnitsOption(required: true);
        var shape = ModelInfoCommand.CreateOmtShapeOption();
        var sourceRoot = ModelInfoCommand.CreateSourceRootOption();
        var command = new Command("package", Strings.GetString("Cli.ModelPackage.Description"));
        command.Arguments.Add(input);
        command.Arguments.Add(output);
        command.Options.Add(scale);
        command.Options.Add(overwrite);
        command.Options.Add(units);
        command.Options.Add(shape);
        command.Options.Add(sourceRoot);
        var grannyOptions = new GrannyModelCommandOptions(command);
        command.SetAction((parse, token) => ExecuteAsync(parse.GetValue(input)!, parse.GetValue(output)!,
            parse.GetValue(scale), parse.GetValue(overwrite), parse.GetValue(units), Console.Out, Console.Error,
            parse.GetValue(shape), grannyOptions.Capture(parse), parse.GetValue(sourceRoot), token));
        return command;
    }

    /// <summary>Delegates package preparation and reports the Shared outcome without locating or launching Blender.</summary>
    /// <param name="input">The selected loose model, retained with its companion source through cleanup.</param>
    /// <param name="output">The exact ZIP destination.</param>
    /// <param name="scale">The finite positive multiplier after conversion to meters.</param>
    /// <param name="overwrite">Whether an existing package may be replaced.</param>
    /// <param name="sourceMetersPerUnit">The required explicit physical source-unit assumption.</param>
    /// <param name="standardOutput">The borrowed result destination, left open.</param>
    /// <param name="error">The borrowed destination for failures outside an operation result.</param>
    /// <param name="omtShapeOrdinal">Optional original OMT shape ordinal.</param>
    /// <param name="readerOptions">Explicit Granny animation choices relative to the retained source root.</param>
    /// <param name="sourceRoot">Optional companion folder, or null for the input-folder default.</param>
    /// <param name="cancellationToken">Cancels source mapping and preparation; terminal outcome reporting remains independent.</param>
    /// <returns>Shared's outcome code: zero for success or skip, one for failure, or 130 for cancellation.</returns>
    internal static async Task<int> ExecuteAsync(string input, string output, double scale, bool overwrite,
        double? sourceMetersPerUnit, TextWriter standardOutput, TextWriter error, int? omtShapeOrdinal,
        IReadOnlyDictionary<string, string>? readerOptions, string? sourceRoot, CancellationToken cancellationToken)
    {
        try
        {
            var result = await ModelWorkflow.PackageAsync(input, output, scale, overwrite, sourceMetersPerUnit,
                omtShapeOrdinal, readerOptions, sourceRoot, cancellationToken).ConfigureAwait(false);
            ModelPackageTextFormatter.Write(standardOutput, result, CancellationToken.None);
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
