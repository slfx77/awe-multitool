// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models.Catalog;

namespace AweMultitool.CLI;

/// <summary>Lists actual model reader/writer registrations and their static conditions through Shared's catalog.</summary>
public static class ModelFormatsCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Registers a metadata-only command that neither opens a source nor checks external tool installation.</summary>
    /// <returns>The formats command with optional invariant JSON output.</returns>
    public static Command Create()
    {
        var json = new Option<bool>("--json") { Description = Strings.GetString("Cli.ModelFormats.Json.Description") };
        var command = new Command("formats", Strings.GetString("Cli.ModelFormats.Description"));
        command.Options.Add(json);
        command.SetAction((parse, token) => ExecuteAsync(parse.GetValue(json), Console.Out,
            Console.OpenStandardOutput(), Console.Error, token));
        return command;
    }

    /// <summary>Snapshots existing registrations and writes descriptions without probing, planning or executing a writer.</summary>
    /// <param name="json">Whether to write UTF-8 JSON instead of text.</param>
    /// <param name="textOutput">The borrowed text output, left open.</param>
    /// <param name="jsonOutput">The borrowed JSON output, left open.</param>
    /// <param name="error">The borrowed destination for catalog or output failures.</param>
    /// <param name="cancellationToken">Cancels capture and formatting.</param>
    /// <returns>Zero on success, one for catalog/output failure, or 130 for caller cancellation.</returns>
    internal static async Task<int> ExecuteAsync(bool json, TextWriter textOutput, Stream jsonOutput,
        TextWriter error, CancellationToken cancellationToken)
    {
        try
        {
            var catalog = ModelWorkflow.CreateFormatCatalog(cancellationToken);
            if (json)
            {
                using var writer = new Utf8JsonWriter(jsonOutput, new JsonWriterOptions { Indented = true });
                ModelFormatJsonFormatter.Write(writer, catalog, cancellationToken);
                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            else ModelFormatTextFormatter.Write(textOutput, catalog, cancellationToken);
            return 0;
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
