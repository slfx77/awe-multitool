using System.CommandLine;
using System.Diagnostics;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.IO;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Decodes OMT canvas chunks to PNG.</summary>
public static class CanvasCommand
{
    /// <summary>Creates the canvas command with its existing input, output, verbosity and loose-image options.</summary>
    /// <returns>The executable command using the shared texture operation.</returns>
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "An .omt file, a directory of them, or a raw OmCv payload"
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = "Output directory for PNG files",
            DefaultValueFactory = _ => "TestOutput"
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = "Report every canvas"
        };
        var looseOption = new Option<bool?>("-l", "--loose")
        {
            Description =
                "Also decode loose image files. Defaults on when the directory holds no containers"
        };

        var command = new Command("canvas", "Decode game images to PNG");
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(verboseOption);
        command.Options.Add(looseOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(outputOption)!,
            parseResult.GetValue(verboseOption),
            parseResult.GetValue(looseOption),
            cancellationToken)));

        return command;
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
            AnsiConsole.MarkupLine($"[red]Error:[/] Not found: {Markup.Escape(input)}");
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
            $"Decoded [green]{decoded}[/] image(s){(failed > 0 ? $", [red]{failed} failed[/]" : "")} " +
            $"in {stopwatch.Elapsed.TotalSeconds:F2}s");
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
                failed += WriteCanvas(
                    payload, Path.GetFileNameWithoutExtension(file), output, verbose, cancellationToken, ref decoded);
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
                failed += WriteCanvas(
                    payload, entry.Name, destination, verbose, cancellationToken, ref decoded);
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

            try
            {
                var image = TextureExportOperation.ExecuteLoose(file, name, destination, cancellationToken);
                decoded++;

                if (verbose)
                {
                    AnsiConsole.MarkupLine(
                        $"  {Markup.Escape(name)} [grey]{image.Width}x{image.Height} {image.Depth}bpp[/]");
                }
            }
            catch (Exception ex) when (LooseImageFile.IsDecodeFailure(ex))
            {
                AnsiConsole.MarkupLine($"  [red]{Markup.Escape(name)}: {Markup.Escape(ex.Message)}[/]");
                failed++;
            }
        }

        return failed;
    }

    /// <summary>Exports one borrowed payload, retaining the CLI's narrow failure classification and verbose metadata.</summary>
    /// <param name="payload">The readable, seekable canvas range, owned and disposed by the enclosing file loop.</param>
    /// <param name="name">The original raw-file stem or disambiguated container entry name.</param>
    /// <param name="output">The existing planned destination directory.</param>
    /// <param name="verbose">Whether to report metadata for a successfully published canvas.</param>
    /// <param name="cancellationToken">Cancels canvas decoding and staged PNG publication.</param>
    /// <param name="decoded">The successful publication count, incremented only after the output is committed.</param>
    /// <returns>Zero for a completed write, or one for an expected malformed canvas or invalid output name.</returns>
    /// <remarks>Cancellation and unclassified source or output failures propagate without counting a failed image.</remarks>
    private static int WriteCanvas(
        Stream payload, string name, string output, bool verbose, CancellationToken cancellationToken, ref int decoded)
    {
        try
        {
            var image = TextureExportOperation.ExecutePayload(payload, name, output, cancellationToken);
            decoded++;

            if (verbose)
            {
                AnsiConsole.MarkupLine(
                    $"  {Markup.Escape(name)} [grey]{image.Width}x{image.Height} {image.Depth}bpp[/]");
            }

            return 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or OverflowException)
        {
            AnsiConsole.MarkupLine($"  [red]{Markup.Escape(name)}: {Markup.Escape(ex.Message)}[/]");
            return 1;
        }
    }
}
