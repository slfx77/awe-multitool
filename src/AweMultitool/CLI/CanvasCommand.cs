using System.CommandLine;
using System.Diagnostics;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Operations;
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

    /// <summary>Decodes every <c>Canv</c> chunk in the given containers, or a bare canvas payload.</summary>
    private static int WriteContainers(
        string[] files, string output, bool verbose, CancellationToken cancellationToken,
        ref int decoded)
    {
        var failed = 0;

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var data = File.ReadAllBytes(file);

            if (OmCvDecoder.IsCanvas(data))
            {
                failed += WriteCanvas(
                    data, Path.GetFileNameWithoutExtension(file), output, verbose, ref decoded);
                continue;
            }

            if (!OmtFile.IsOmt(data))
            {
                continue;
            }

            var destination = Path.Combine(output, Path.GetFileNameWithoutExtension(file));

            foreach (var entry in OmtFile.GetFileList(data)
                         .Where(entry => entry.Directory == OmtFile.CanvasType))
            {
                cancellationToken.ThrowIfCancellationRequested();
                failed += WriteCanvas(
                    data.AsSpan((int)entry.Offset, (int)entry.Size),
                    entry.Name, destination, verbose, ref decoded);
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

        foreach (var file in LooseImageIndex.Enumerate(root, cancellationToken))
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
                var image = TextureExportOperation.ExecuteLoose(file, name, destination);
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
    /// <returns>Zero for a completed write, or one for an expected malformed canvas or invalid output name.</returns>
    private static int WriteCanvas(
        ReadOnlySpan<byte> payload, string name, string output, bool verbose, ref int decoded)
    {
        try
        {
            var image = TextureExportOperation.ExecutePayload(payload, name, output);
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