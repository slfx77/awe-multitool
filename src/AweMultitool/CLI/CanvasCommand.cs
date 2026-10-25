using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using System.Diagnostics;
using System.Globalization;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Decodes OMT canvas chunks to PNG.</summary>
public static class CanvasCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Creates the canvas command with unchanged batch defaults and optional single-image frame or mip selection.</summary>
    /// <returns>The executable command using the shared texture operation.</returns>
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = Strings.GetString("Cli.Canvas.Input.Description")
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = Strings.GetString("Cli.Canvas.Output.Description"),
            DefaultValueFactory = _ => "TestOutput"
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = Strings.GetString("Cli.Canvas.Verbose.Description")
        };
        var looseOption = new Option<bool?>("-l", "--loose")
        {
            Description =
                Strings.GetString("Cli.Canvas.Loose.Description")
        };
        var frameOption = new Option<int?>("--frame")
        {
            Description = Strings.GetString("Cli.Canvas.Frame.Description")
        };
        var mipOption = new Option<int?>("--mip")
        {
            Description = Strings.GetString("Cli.Canvas.Mip.Description")
        };

        var command = new Command("canvas", Strings.GetString("Cli.Canvas.Description"));
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(verboseOption);
        command.Options.Add(looseOption);
        command.Options.Add(frameOption);
        command.Options.Add(mipOption);
        command.Validators.Add(result =>
        {
            // Preserve parser errors for missing or nonnumeric values instead of reading a failed conversion.
            if (result.GetResult(frameOption) is { Tokens.Count: 1 } frameResult &&
                int.TryParse(frameResult.Tokens[0].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var frame) && frame < 0)
                result.AddError(Strings.GetString("Cli.Canvas.FrameMustBeZeroOrGreater"));
            if (result.GetResult(mipOption) is { Tokens.Count: 1 } mipResult &&
                int.TryParse(mipResult.Tokens[0].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mip) && mip < 0)
                result.AddError(Strings.GetString("Cli.Canvas.MipMustBeZeroOrGreater"));
        });

        command.SetAction((parseResult, cancellationToken) =>
        {
            var frame = parseResult.GetValue(frameOption);
            var mip = parseResult.GetValue(mipOption);
            return Task.FromResult(frame.HasValue || mip.HasValue
                ? ExecuteSubresource(parseResult.GetValue(inputArgument)!, parseResult.GetValue(outputOption)!,
                    parseResult.GetValue(verboseOption), frame ?? 0, mip ?? 0, cancellationToken)
                : Execute(parseResult.GetValue(inputArgument)!, parseResult.GetValue(outputOption)!,
                    parseResult.GetValue(verboseOption), parseResult.GetValue(looseOption), cancellationToken));
        });

        return command;
    }

    /// <summary>Exports one explicitly selected loose-image subresource without entering container or directory discovery.</summary>
    /// <param name="input">One loose image path; a directory is not an implicit batch selection.</param>
    /// <param name="output">The flat output directory for this single-file request.</param>
    /// <param name="verbose">Whether the committed image reports its selected dimensions and bit depth.</param>
    /// <param name="frameIndex">The requested zero-based stored frame, or zero when omitted.</param>
    /// <param name="mipLevel">The requested zero-based authored mip, or zero when omitted.</param>
    /// <param name="cancellationToken">Cancels before source access, during decoding and before publication.</param>
    /// <returns>One for an invalid source or classified image failure; otherwise zero after PNG publication.</returns>
    /// <remarks>Cancellation and unexpected faults propagate. Expected decode and output failures retain the loose-image CLI classification.</remarks>
    internal static int ExecuteSubresource(string input, string output, bool verbose,
        int frameIndex, int mipLevel, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Directory.Exists(input))
        {
            AnsiConsole.MarkupLine(Strings.GetString("Cli.Canvas.ErrorFrameAndMipRequireOneLoose"));
            return 1;
        }
        if (!File.Exists(input))
        {
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Canvas.ErrorNotFound"), Markup.Escape(input)));
            return 1;
        }
        var stopwatch = Stopwatch.StartNew();
        var decoded = 0;
        var failed = 0;
        var name = Path.GetFileNameWithoutExtension(input);
        try
        {
            var outputName = TextureExportOperation.SubresourceName(name, frameIndex, mipLevel);
            var image = TextureExportOperation.ExecuteLooseSubresource(input, name, output, frameIndex, mipLevel, cancellationToken);
            decoded++;
            if (verbose)
                AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Canvas.XBpp"), Markup.Escape(outputName), image.Width, image.Height, image.Depth));
        }
        catch (Exception error) when (LooseImageFile.IsDecodeFailure(error))
        {
            AnsiConsole.MarkupLine($"  [red]{Markup.Escape(name)}: {Markup.Escape(error.Message)}[/]");
            failed++;
        }
        stopwatch.Stop();
        AnsiConsole.MarkupLine(
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Canvas.DecodedImageSInS"), decoded, (failed > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Canvas.Failed"), failed) : ""), stopwatch.Elapsed.TotalSeconds));
        return failed > 0 ? 1 : 0;
    }

    /// <summary>Preserves CLI discovery and reporting while exporting each admitted image through the texture operation.</summary>
    /// <returns>One for missing input or classified image failures; otherwise zero.</returns>
    /// <remarks>Cancellation and unclassified source or output failures propagate to the CLI host.</remarks>
    internal static int Execute(
        string input, string output, bool verbose, bool? loose = null,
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
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Canvas.ErrorNotFound"), Markup.Escape(input)));
            return 1;
        }

        var stopwatch = Stopwatch.StartNew();
        var decoded = 0;
        var failed = WriteContainers(files, output, verbose, cancellationToken, ref decoded);

        // Generations 3 and 4 ship no container at all, so a directory holding none is one of those
        // and its art is entirely loose. Defaulting on there keeps `canvas <install> -o png` working
        // for every game, while an existing invocation against the container games is unchanged.
        var containers = decoded > 0 || failed > 0;
        if (Directory.Exists(input) && (loose ?? !containers))
        {
            failed += WriteLoose(input, output, verbose, cancellationToken, ref decoded);
        }

        stopwatch.Stop();
        AnsiConsole.MarkupLine(
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Canvas.DecodedImageSInS"), decoded, (failed > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Canvas.Failed"), failed) : ""), stopwatch.Elapsed.TotalSeconds));
        return failed > 0 ? 1 : 0;
    }

    /// <summary>Decodes each canvas through an independent bounded cursor while retaining one source owner per file.</summary>
    /// <param name="files">The discovered containers or directly selected raw canvas.</param>
    /// <param name="output">The existing output root, with container stems retained as subdirectories.</param>
    /// <param name="verbose">Whether each successful image reports dimensions and bit depth.</param>
    /// <param name="cancellationToken">Cancels between files, directory reads, canvas decoding and PNG publication.</param>
    /// <param name="decoded">The successful publication count accumulated across container and loose files.</param>
    /// <returns>The number of classified per-canvas failures; source and directory failures propagate.</returns>
    /// <remarks>Ranges borrow the retained file handle and cannot read neighboring chunks. Each range closes before
    /// its source owner; neither container bytes nor encoded canvas payloads are copied into whole-file buffers.</remarks>
    private static int WriteContainers(
        string[] files, string output, bool verbose, CancellationToken cancellationToken,
        ref int decoded)
    {
        var failed = 0;
        var operation = TextureExportOperation.CreatePayloadRecovery();
        Span<byte> header = stackalloc byte[8];

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var source = File.OpenRead(file);
            var probed = source.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            source.Position = 0;
            cancellationToken.ThrowIfCancellationRequested();

            if (OmCvDecoder.IsCanvas(header[..probed]))
            {
                using var payload = new ReadOnlyFileRangeStream(source.SafeFileHandle, 0, source.Length);
                var name = Path.GetFileNameWithoutExtension(file);
                var result = operation.ExecuteAsync((payload, name, output), cancellationToken).GetAwaiter().GetResult();
                failed += ReportOutcome(result, name, verbose, TextureExportOperation.IsPayloadFailure, ref decoded);
                continue;
            }

            if (!OmtFile.IsOmt(header[..probed]))
            {
                continue;
            }

            var destination = Path.Combine(output, Path.GetFileNameWithoutExtension(file));

            foreach (var entry in OmtFile.Read(source, cancellationToken).Entries
                         .Where(entry => entry.Directory == OmtFile.CanvasType))
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var payload = new ReadOnlyFileRangeStream(source.SafeFileHandle, entry.Offset, entry.Size);
                var result = operation.ExecuteAsync((payload, entry.Name, destination), cancellationToken).GetAwaiter().GetResult();
                failed += ReportOutcome(result, entry.Name, verbose, TextureExportOperation.IsPayloadFailure, ref decoded);
            }
        }

        return failed;
    }

    /// <summary>Decodes the loose image files under an install, mirroring their own directories.</summary>
    private static int WriteLoose(
        string root, string output, bool verbose, CancellationToken cancellationToken, ref int decoded)
    {
        var failed = 0;
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var operation = TextureExportOperation.CreateLooseRecovery();

        foreach (var file in LooseImageIndex.EnumerateSupportedImages(root, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var directory = Path.GetDirectoryName(file);
            var relative = directory is null ? "" : Path.GetRelativePath(root, directory);
            var destination = relative is "." or ""
                ? Path.Combine(output, "loose")
                : Path.Combine(output, "loose", relative);

            var name = TextureExportOperation.PlanName(Path.GetFileNameWithoutExtension(file), file,
                destination, taken, appendExtensionOnCollision: true);

            var result = operation.ExecuteAsync((file, name, destination), cancellationToken).GetAwaiter().GetResult();
            failed += ReportOutcome(result, name, verbose, LooseImageFile.IsDecodeFailure, ref decoded);
        }

        return failed;
    }

    /// <summary>Reports the endpoint's shared item result without changing its output name or cancellation boundary.</summary>
    /// <param name="result">The completed publication metadata or original failure accepted by that endpoint.</param>
    /// <param name="name">The original raw or container name, or the already collision-planned loose stem.</param>
    /// <param name="verbose">Whether to report metadata for a successfully published canvas.</param>
    /// <param name="isExpectedFailure">The same endpoint policy applied to its original success-reporting code.</param>
    /// <param name="decoded">The successful publication count, incremented only after the output is committed.</param>
    /// <returns>Zero for a completed write, or one for an endpoint-classified failure.</returns>
    /// <remarks>The success count precedes verbose reporting, retaining the original count if that report fails.
    /// Error-reporting failures propagate. No cancellation check follows a committed image.</remarks>
    private static int ReportOutcome(
        OperationAttempt<(int Width, int Height, int Depth)> result, string name, bool verbose,
        Func<Exception, bool> isExpectedFailure, ref int decoded)
    {
        var failure = result.Failure;
        if (failure is null)
        {
            try
            {
                decoded++;
                if (verbose)
                {
                    var image = result.Value;
                    AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Canvas.XBpp"), Markup.Escape(name), image.Width, image.Height, image.Depth));
                }
                return 0;
            }
            catch (Exception error) when (isExpectedFailure(error))
            {
                failure = error;
            }
        }
        AnsiConsole.MarkupLine($"  [red]{Markup.Escape(name)}: {Markup.Escape(failure.Message)}[/]");
        return 1;
    }
}
