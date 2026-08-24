using System.CommandLine;
using System.Diagnostics;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Canvas;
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
            Description = "An .omt file, a directory of them, or a raw OmCv payload",
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = "Output directory for PNG files",
            DefaultValueFactory = _ => "TestOutput",
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = "Report every canvas",
        };

        var command = new Command("canvas", "Decode OMT canvas bitmaps to PNG");
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(verboseOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(outputOption)!,
            parseResult.GetValue(verboseOption),
            cancellationToken)));

        return command;
    }

    internal static int Execute(
        string input, string output, bool verbose, CancellationToken cancellationToken = default)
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
        var failed = 0;

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var data = File.ReadAllBytes(file);

            if (OmCvDecoder.IsCanvas(data))
            {
                failed += WriteCanvas(data, Path.GetFileNameWithoutExtension(file), output, verbose, ref decoded);
                continue;
            }

            if (!OmtFile.IsOmt(data))
            {
                continue;
            }

            var stem = Path.GetFileNameWithoutExtension(file);
            var destination = Path.Combine(output, stem);

            foreach (var entry in OmtFile.GetFileList(data))
            {
                if (entry.Directory != OmtFile.CanvasType)
                {
                    continue;
                }

                cancellationToken.ThrowIfCancellationRequested();
                var payload = data.AsSpan((int)entry.Offset, (int)entry.Size);
                failed += WriteCanvas(payload, entry.Name, destination, verbose, ref decoded);
            }
        }

        stopwatch.Stop();
        AnsiConsole.MarkupLine(
            $"Decoded [green]{decoded}[/] canvas(es){(failed > 0 ? $", [red]{failed} failed[/]" : "")} " +
            $"in {stopwatch.Elapsed.TotalSeconds:F2}s");
        return failed > 0 ? 1 : 0;
    }

    private static int WriteCanvas(
        ReadOnlySpan<byte> payload, string name, string output, bool verbose, ref int decoded)
    {
        try
        {
            var image = OmCvDecoder.Decode(payload, name);
            var destination = Core.Formats.Archives.ArchiveExtractionPath.Resolve(output, name + ".png");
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
