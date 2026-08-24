using System.CommandLine;
using System.Diagnostics;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Omt;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>
/// Lists and extracts the <c>Wave</c> chunks of OMT containers, with the authoring metadata the
/// payloads carry.
/// </summary>
public static class AudioCommand
{
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "An .omt file, a directory of them, or a .wav file",
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = "Output directory for extracted .wav files",
            DefaultValueFactory = _ => "TestOutput",
        };
        var listOption = new Option<bool>("-l", "--list")
        {
            Description = "List sounds without extracting them",
        };
        var metadataOption = new Option<bool>("-m", "--metadata")
        {
            Description = "Show loop points, cue markers and INFO credits",
        };

        var command = new Command("audio", "List or extract OMT sound chunks");
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(listOption);
        command.Options.Add(metadataOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(outputOption)!,
            parseResult.GetValue(listOption),
            parseResult.GetValue(metadataOption),
            cancellationToken)));

        return command;
    }

    internal static int Execute(
        string input, string output, bool list, bool metadata,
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
        var total = 0;
        var failed = 0;
        var duration = TimeSpan.Zero;
        var looping = 0;

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var data = File.ReadAllBytes(file);

            // A loose .wav is handled too, so a previously extracted file can be inspected in place.
            if (WaveFile.IsWave(data))
            {
                failed += Report(
                    data, Path.GetFileNameWithoutExtension(file), output, list, metadata,
                    ref total, ref duration, ref looping);
                continue;
            }

            if (!OmtFile.IsOmt(data))
            {
                continue;
            }

            var entries = OmtFile.GetFileList(data)
                .Where(entry => entry.Directory == OmtFile.WaveType)
                .ToList();

            if (entries.Count == 0)
            {
                continue;
            }

            AnsiConsole.MarkupLine(
                $"[green]{Markup.Escape(Path.GetFileName(file))}[/] [grey]{entries.Count} sound(s)[/]");

            var destination = Path.Combine(output, Path.GetFileNameWithoutExtension(file));
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var payload = data.AsSpan((int)entry.Offset, (int)entry.Size).ToArray();
                failed += Report(
                    payload, entry.Name, destination, list, metadata,
                    ref total, ref duration, ref looping);
            }
        }

        stopwatch.Stop();

        var verb = list ? "Listed" : "Extracted";
        AnsiConsole.MarkupLine(
            $"\n{verb} [green]{total}[/] sound(s){(failed > 0 ? $", [red]{failed} failed[/]" : "")} — " +
            $"[grey]{duration.TotalMinutes:F1} min total, {looping} looping[/] " +
            $"in {stopwatch.Elapsed.TotalSeconds:F2}s");
        return failed > 0 ? 1 : 0;
    }

    private static int Report(
        byte[] payload, string name, string output, bool list, bool metadata,
        ref int total, ref TimeSpan duration, ref int looping)
    {
        WaveFile wave;
        try
        {
            wave = WaveFile.Read(payload);
        }
        catch (InvalidDataException ex)
        {
            AnsiConsole.MarkupLine($"  [red]{Markup.Escape(name)}: {Markup.Escape(ex.Message)}[/]");
            return 1;
        }

        total++;
        duration += wave.Duration;
        if (wave.Loops.Count > 0)
        {
            looping++;
        }

        // A non-PCM payload is still a complete RIFF file and extracts fine, but it will not play
        // everywhere, so it is worth calling out rather than passing over silently.
        var codec = wave.Format.IsPcm ? "" : $" [yellow]({wave.Format.Tag})[/]";
        AnsiConsole.MarkupLine(
            $"  {Markup.Escape(name)} [grey]{wave.Format.Describe()}, " +
            $"{wave.Duration.TotalSeconds:F2}s, {payload.Length:N0} bytes[/]{codec}");

        if (metadata)
        {
            WriteMetadata(wave);
        }

        if (list)
        {
            return 0;
        }

        var destination = Core.Formats.Archives.ArchiveExtractionPath.Resolve(output, name + ".wav");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, payload);
        return 0;
    }

    private static void WriteMetadata(WaveFile wave)
    {
        foreach (var loop in wave.Loops)
        {
            var seconds = wave.Format.SampleRate > 0
                ? $" ({loop.Start / (double)wave.Format.SampleRate:F2}s–{loop.End / (double)wave.Format.SampleRate:F2}s)"
                : "";
            AnsiConsole.MarkupLine(
                $"      [blue]loop[/] {loop.Start:N0}–{loop.End:N0}{seconds}" +
                $" {(loop.IsInfinite ? "forever" : $"x{loop.PlayCount}")}");
        }

        foreach (var cue in wave.Cues)
        {
            var label = string.IsNullOrEmpty(cue.Label) ? "" : $" \"{Markup.Escape(cue.Label)}\"";
            AnsiConsole.MarkupLine($"      [blue]cue[/] {cue.Id} @ {cue.Position:N0}{label}");
        }

        foreach (var (tag, value) in wave.Info)
        {
            AnsiConsole.MarkupLine($"      [grey]{Markup.Escape(tag)}[/] {Markup.Escape(value)}");
        }
    }
}
