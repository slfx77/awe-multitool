using System.CommandLine;
using System.Diagnostics;
using JimmyPCTool.Core.Formats.Archives;
using JimmyPCTool.Core.Formats.Archives.InstallShield;
using JimmyPCTool.Core.Formats.DiscImage;
using JimmyPCTool.Core.Formats.Omt;
using Spectre.Console;

namespace JimmyPCTool.CLI;

/// <summary>Extracts any supported container: InstallShield 5 cabinets and OMT databases.</summary>
public static class ArchiveCommand
{
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "Path to a DATA1.HDR/DATA1.CAB InstallShield cabinet or an .omt container",
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = "Output directory",
            DefaultValueFactory = _ => "TestOutput",
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = "List every extracted file",
        };

        var command = new Command("archive", "Extract an InstallShield cabinet or OMT container");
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

        if (!File.Exists(input))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] File not found: {Markup.Escape(input)}");
            return 1;
        }

        var stopwatch = Stopwatch.StartNew();
        int written;

        try
        {
            if (DiscImageArchive.IsDiscImage(input))
            {
                written = ExtractDisc(input, output, verbose, cancellationToken);
            }
            else if (Is5CabArchive.IsIs5Cab(input))
            {
                written = ExtractCabinet(input, output, verbose, cancellationToken);
            }
            else if (OmtFile.IsOmt(input))
            {
                written = ExtractOmt(input, output, verbose, cancellationToken);
            }
            else
            {
                AnsiConsole.MarkupLine(
                    $"[red]Error:[/] Not a recognised container: {Markup.Escape(input)}");
                return 1;
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(ex.Message)}");
            return 1;
        }

        stopwatch.Stop();
        AnsiConsole.MarkupLine(
            $"Extracted [green]{written}[/] file(s) to {Markup.Escape(output)} " +
            $"in {stopwatch.Elapsed.TotalSeconds:F2}s");
        return 0;
    }

    private static int ExtractDisc(
        string input, string output, bool verbose, CancellationToken cancellationToken)
    {
        var entries = DiscImageArchive.GetFileList(input);
        AnsiConsole.MarkupLine($"CD image: [green]{entries.Count}[/] file(s)");

        if (verbose)
        {
            foreach (var entry in entries)
            {
                AnsiConsole.MarkupLine($"  {Markup.Escape(entry.FullName)} [grey]{entry.Size:N0} bytes[/]");
            }
        }

        return DiscImageArchive.ExtractFiles(input, output, onProgress: null, cancellationToken);
    }

    private static int ExtractCabinet(
        string input, string output, bool verbose, CancellationToken cancellationToken)
    {
        var headerPath = Is5CabArchive.FindHeaderVolume(input)
            ?? throw new FileNotFoundException($"No InstallShield .hdr volume found for '{input}'.");
        var dataPath = Is5CabArchive.FindDataVolume(headerPath);

        var entries = Is5CabArchive.GetFileList(File.ReadAllBytes(headerPath));
        AnsiConsole.MarkupLine(
            $"InstallShield 5 cabinet: [green]{entries.Count}[/] file(s) in " +
            $"[green]{entries.Select(e => e.Directory).Distinct(StringComparer.OrdinalIgnoreCase).Count()}[/] directory(ies)");

        using var data = File.OpenRead(dataPath);
        var written = 0;

        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = Is5CabArchive.ReadEntry(data, entry);
            WriteEntry(output, entry, bytes, verbose);
            written++;
        }

        return written;
    }

    private static int ExtractOmt(
        string input, string output, bool verbose, CancellationToken cancellationToken)
    {
        var data = File.ReadAllBytes(input);
        var entries = OmtFile.GetFileList(data);
        AnsiConsole.MarkupLine(
            $"OMT container: [green]{entries.Count}[/] chunk(s) across " +
            $"[green]{entries.Select(e => e.Directory).Distinct(StringComparer.Ordinal).Count()}[/] type(s)");

        var root = Path.Combine(output, Path.GetFileNameWithoutExtension(input));
        var written = 0;

        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = data.AsSpan((int)entry.Offset, (int)entry.Size).ToArray();

            // Wave chunks are complete RIFF files already, so give them a usable extension.
            var name = entry.Directory == OmtFile.WaveType ? entry.Name + ".wav" : entry.Name;
            WriteEntry(root, new ArchiveEntry
            {
                Name = name,
                Directory = entry.Directory,
                Size = entry.Size,
                Offset = entry.Offset,
                Id = entry.Id,
            }, bytes, verbose);
            written++;
        }

        return written;
    }

    private static void WriteEntry(string root, ArchiveEntry entry, byte[] bytes, bool verbose)
    {
        var destination = ArchiveExtractionPath.Resolve(root, entry.FullName);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, bytes);

        if (verbose)
        {
            AnsiConsole.MarkupLine($"  {Markup.Escape(entry.FullName)} [grey]{bytes.Length:N0} bytes[/]");
        }
    }
}
