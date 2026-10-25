using System.Globalization;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using System.Diagnostics;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Extracts any supported container: InstallShield 5 cabinets and OMT databases.</summary>
public static class ArchiveCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Creates the existing archive command, options and defaults with asynchronous operation execution.</summary>
    /// <returns>The command retaining its original input, output and verbose contracts.</returns>
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = Strings.GetString("Cli.Archive.Input.Description")
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = Strings.GetString("Cli.Archive.Output.Description"),
            DefaultValueFactory = _ => "TestOutput"
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = Strings.GetString("Cli.Archive.Verbose.Description")
        };

        var command = new Command("archive", Strings.GetString("Cli.Archive.Description"));
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(verboseOption);

        command.SetAction((parseResult, cancellationToken) => ExecuteAsync(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(outputOption)!,
            parseResult.GetValue(verboseOption),
            cancellationToken));

        return command;
    }

    /// <summary>Retains the synchronous entry point used by existing callers and compatibility tests.</summary>
    /// <param name="input">The original source path.</param>
    /// <param name="output">The original output root.</param>
    /// <param name="verbose">Whether to print individual entry names and lengths.</param>
    /// <param name="cancellationToken">Independent extraction cancellation.</param>
    /// <returns>Zero on complete extraction, or one for the existing supported failure categories.</returns>
    internal static int Execute(string input, string output, bool verbose, CancellationToken cancellationToken = default)
        => ExecuteAsync(input, output, verbose, cancellationToken).GetAwaiter().GetResult();

    /// <summary>Presents the registered extraction operation without owning format readers, payload buffers or output publication.</summary>
    /// <param name="input">The source passed unchanged to the operation.</param>
    /// <param name="output">The destination passed unchanged to the operation and completion message.</param>
    /// <param name="verbose">Whether to print source-ordered entry observations.</param>
    /// <param name="cancellationToken">Cancels parsing, decoding and bounded publication; cancellation propagates.</param>
    /// <returns>The legacy success or failure exit code, leaving already committed files in place.</returns>
    private static async Task<int> ExecuteAsync(
        string input, string output, bool verbose, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!File.Exists(input))
        {
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Archive.ErrorFileNotFound"), Markup.Escape(input)));
            return 1;
        }

        var stopwatch = Stopwatch.StartNew();
        int written;

        try
        {
            var request = new ArchiveExtractionRequest(input, output,
                catalogOpened: catalog => WriteCatalog(catalog, verbose),
                itemWritten: verbose ? WriteEntry : null);
            written = await AweOperations.ExtractArchiveAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
        {
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Archive.Error"), Markup.Escape(ex.Message)));
            return 1;
        }

        stopwatch.Stop();
        AnsiConsole.MarkupLine(
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Archive.ExtractedFileSToInS"), written, Markup.Escape(output), stopwatch.Elapsed.TotalSeconds));
        return 0;
    }

    /// <summary>Prints the original family-specific header and pre-extraction disc listing.</summary>
    /// <param name="catalog">Parsed metadata in source order, with the original format-specific counts.</param>
    /// <param name="verbose">Whether to list disc entries before shared staged extraction starts.</param>
    private static void WriteCatalog(ArchiveExtractionCatalog catalog, bool verbose)
    {
        switch (catalog.Kind)
        {
            case ArchiveExtractionKind.Disc:
                AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Archive.CDImageFileS"), catalog.Entries.Count));
                if (verbose)
                    foreach (var entry in catalog.Entries) WriteEntry(entry, entry.Size);
                break;
            case ArchiveExtractionKind.Cabinet:
                AnsiConsole.MarkupLine(
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Archive.InstallShieldCabinetFileSInDirectoryIes"), catalog.MajorVersion, catalog.Entries.Count, catalog.GroupCount));
                break;
            case ArchiveExtractionKind.Omt:
                AnsiConsole.MarkupLine(
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Archive.OMTContainerChunkSAcrossTypeS"), catalog.Entries.Count, catalog.GroupCount));
                break;
        }
    }

    /// <summary>Prints one completed cabinet/OMT entry or one listed disc entry using the unchanged verbose format.</summary>
    /// <param name="entry">The exact output-relative name selected by the format adapter.</param>
    /// <param name="bytes">The decoded file size; Wave payloads already include their RIFF data.</param>
    private static void WriteEntry(ArchiveEntry entry, long bytes)
        => AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Archive.Bytes"), Markup.Escape(entry.FullName), bytes));
}
