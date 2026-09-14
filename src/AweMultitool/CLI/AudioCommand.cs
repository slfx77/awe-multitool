using System.CommandLine;
using System.Diagnostics;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>
///     Lists and extracts OMT <c>Wave</c> chunks and loose RIFF files, with the authoring metadata their
///     payloads carry.
/// </summary>
public static class AudioCommand
{
    /// <summary>Creates the audio command with its existing input, output, listing and metadata options.</summary>
    /// <returns>The command whose action invokes the synchronous listing or extraction workflow.</returns>
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "An .omt/.wav/.sbv file, or a directory containing them"
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = "Output directory for extracted .wav files",
            DefaultValueFactory = _ => "TestOutput"
        };
        var listOption = new Option<bool>("-l", "--list")
        {
            Description = "List sounds without extracting them"
        };
        var metadataOption = new Option<bool>("-m", "--metadata")
        {
            Description = "Show loop points, cue markers and INFO credits"
        };

        var command = new Command("audio", "List or extract game sounds as RIFF WAVE files");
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

    /// <summary>Lists or extracts supported input sounds in their existing discovery and chunk order.</summary>
    /// <param name="input">A direct file or directory of candidate sources.</param>
    /// <param name="output">The root used by the existing loose and container output layout.</param>
    /// <param name="list">Whether to report sounds without creating output files.</param>
    /// <param name="metadata">Whether to print loop, cue and INFO metadata.</param>
    /// <param name="cancellationToken">Cancels discovery, bounded metadata reads and copying before output publication.</param>
    /// <returns>Zero on success, or one for a missing or unrecognized direct input or a counted malformed sound.</returns>
    /// <exception cref="OperationCanceledException">Cancellation is observed at a workflow boundary.</exception>
    /// <exception cref="IOException">An uncaught source read or output write fails.</exception>
    internal static int Execute(
        string input, string output, bool list, bool metadata,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var directoryInput = Directory.Exists(input);
        string[] files;
        if (directoryInput)
        {
            files = AudioFileIndex.Enumerate(input, cancellationToken).ToArray();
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
        var looseNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var containerNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "loose" };

        using var reader = new AudioExportReadSession();
        Span<byte> header = stackalloc byte[12];
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var source = reader.OpenSource(file);
            var probed = source.ReadAtLeast(header, header.Length, false);
            source.Position = 0;

            // Extensions select candidates only. A shipped .sbv is an ordinary RIFF WAVE file, and
            // a direct file with any extension keeps the format-sniffing behavior this verb had.
            if (WaveFile.IsWave(header[..probed]))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var displayName = name;
                var looseDestination = output;

                if (source.Length > int.MaxValue)
                    throw new IOException("The audio payload exceeds the supported signed 32-bit length.");
                var reference = new AudioRef
                {
                    Origin = AudioOrigin.LooseFile, SourcePath = file, Name = name,
                    RelativePath = Path.GetRelativePath(input, file), Length = (int)source.Length
                };
                if (directoryInput)
                {
                    displayName = reference.RelativePath;
                    name = AudioExportLayout.LooseName(reference, looseNames);
                    looseDestination = Path.Combine(output, "loose");
                }

                failed += Report(
                    source, new AudioExportRequest(reader, reference, looseDestination, name),
                    displayName, list, metadata, ref total, ref duration, ref looping, cancellationToken);
                continue;
            }

            if (!OmtFile.IsOmt(header[..probed]))
            {
                if (!directoryInput)
                {
                    AnsiConsole.MarkupLine(
                        $"[red]Error:[/] {Markup.Escape(input)} is not a RIFF WAVE or OMT file.");
                    return 1;
                }

                continue;
            }

            var entries = OmtFile.Read(source, cancellationToken).Entries
                .Where(entry => entry.Directory == OmtFile.WaveType)
                .ToList();

            if (entries.Count == 0)
            {
                continue;
            }

            AnsiConsole.MarkupLine(
                $"[green]{Markup.Escape(Path.GetFileName(file))}[/] [grey]{entries.Count} sound(s)[/]");

            var destination = Path.Combine(
                output, AudioExportLayout.ContainerName(file, containerNames));
            var soundNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var reference = new AudioRef
                {
                    Origin = AudioOrigin.LiveChunk, SourcePath = file, Name = entry.Name,
                    ChunkId = entry.Id, Offset = (int)entry.Offset, Length = (int)entry.Size
                };
                using var payload = reader.OpenRead(reference);
                failed += Report(payload, new AudioExportRequest(reader, reference, destination,
                    AudioExportLayout.SoundName(entry.Name, soundNames)), entry.Name, list, metadata,
                    ref total, ref duration, ref looping, cancellationToken);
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

    /// <summary>Validates and reports one sound, then delegates its optional raw write to the common operation.</summary>
    /// <param name="payload">A borrowed bounded RIFF cursor; reading metadata leaves its position unchanged.</param>
    /// <param name="request">The same retained source occurrence and planned output used for the optional write.</param>
    /// <param name="displayName">The unchanged diagnostic label.</param>
    /// <param name="list">Whether writing is disabled.</param>
    /// <param name="metadata">Whether to print authored metadata.</param>
    /// <param name="total">The running count of successfully parsed sounds.</param>
    /// <param name="duration">The accumulated duration of parsed sounds.</param>
    /// <param name="looping">The count of parsed sounds with loop metadata.</param>
    /// <param name="cancellationToken">Cancels bounded metadata reads and staged output before publication.</param>
    /// <returns>One for the existing InvalidDataException parse failure; otherwise zero.</returns>
    /// <exception cref="IOException">The common writer cannot complete the output.</exception>
    private static int Report(
        Stream payload, AudioExportRequest request, string displayName, bool list, bool metadata,
        ref int total, ref TimeSpan duration, ref int looping, CancellationToken cancellationToken)
    {
        WaveFile wave;
        try
        {
            wave = WaveFile.Read(payload, cancellationToken);
        }
        catch (InvalidDataException ex)
        {
            AnsiConsole.MarkupLine($"  [red]{Markup.Escape(displayName)}: {Markup.Escape(ex.Message)}[/]");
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
            $"  {Markup.Escape(displayName)} [grey]{wave.Format.Describe()}, " +
            $"{wave.Duration.TotalSeconds:F2}s, {payload.Length:N0} bytes[/]{codec}");

        if (metadata)
        {
            WriteMetadata(wave);
        }

        if (list)
        {
            return 0;
        }

        AudioExportOperation.Execute(request, cancellationToken);
        return 0;
    }

    /// <summary>Prints the parsed loop ranges, cue labels and INFO credits in their existing order.</summary>
    /// <param name="wave">The already validated sound and authored metadata.</param>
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
