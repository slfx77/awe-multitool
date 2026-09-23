using System.CommandLine;
using System.Diagnostics;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Omt;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Decodes OMT canvas chunks to PNG.</summary>
public static class CanvasCommand
{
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

            var name = OutputName(file, destination, taken);

            try
            {
                var image = LooseImageFile.Decode(file);
                OmtAssetWriter.WriteCanvas(image, name, destination);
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

    /// <summary>
    ///     The stem to write one loose image under, keeping the source extension only when dropping it
    ///     would collide.
    /// </summary>
    /// <remarks>
    ///     Every output is a PNG, so two sources whose names differ only by extension would land on the
    ///     same file. That is not hypothetical: <i>Nighty Nightmare</i> ships nine pairs — six inventory
    ///     portraits, the loading screen and two menu frames — as both a JPEG or PNG and a Targa in the
    ///     same directory, and a flat rename silently loses one of each. The first spelling in
    ///     enumeration order keeps the plain name and later ones carry their source extension, so a
    ///     tree that has no collisions is unaffected and one that does keeps every file.
    /// </remarks>
    private static string OutputName(string file, string destination, HashSet<string> taken)
    {
        var stem = Path.GetFileNameWithoutExtension(file);
        if (taken.Add(Path.Combine(destination, stem)))
        {
            return stem;
        }

        return stem + Path.GetExtension(file);
    }

    private static int WriteCanvas(
        ReadOnlySpan<byte> payload, string name, string output, bool verbose, ref int decoded)
    {
        try
        {
            var image = OmCvDecoder.Decode(payload, name);
            var destination = ArchiveExtractionPath.Resolve(output, name + ".png");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            ImageWriter.WritePng(destination, image.Width, image.Height, image.Rgba);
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