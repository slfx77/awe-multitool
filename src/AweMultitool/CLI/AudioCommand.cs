using System.Globalization;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using System.Diagnostics;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Media;
using AweMultitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>
///     Lists and extracts OMT <c>Wave</c> chunks and loose RIFF files, with the authoring metadata their
///     payloads carry. Explicit encoded candidates can also be listed or copied without decoder admission.
/// </summary>
public static class AudioCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Creates the audio command with its existing input, output, listing and metadata options.</summary>
    /// <returns>The command whose action invokes the synchronous listing or extraction workflow.</returns>
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = Strings.GetString("Cli.Audio.Input.Description")
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = Strings.GetString("Cli.Audio.Output.Description"),
            DefaultValueFactory = _ => "TestOutput"
        };
        var listOption = new Option<bool>("-l", "--list")
        {
            Description = Strings.GetString("Cli.Audio.List.Description")
        };
        var metadataOption = new Option<bool>("-m", "--metadata")
        {
            Description = Strings.GetString("Cli.Audio.Metadata.Description")
        };
        var includeEncodedOption = new Option<bool>("--include-encoded")
        {
            Description = Strings.GetString("Cli.Audio.IncludeEncoded.Description")
        };

        var command = new Command("audio", Strings.GetString("Cli.Audio.Description"));
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(listOption);
        command.Options.Add(metadataOption);
        command.Options.Add(includeEncodedOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(outputOption)!,
            parseResult.GetValue(listOption),
            parseResult.GetValue(metadataOption),
            parseResult.GetValue(includeEncodedOption),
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
        CancellationToken cancellationToken = default) =>
        Execute(input, output, list, metadata, includeEncoded: false, cancellationToken);

    /// <summary>Optionally lists or copies the same unprobed loose audio candidates as the native Audio pane.</summary>
    /// <param name="input">A direct source or directory, retaining WAVE and OMT magic precedence.</param>
    /// <param name="output">The unchanged direct or root-relative export destination.</param>
    /// <param name="list">Whether to report without writing files.</param>
    /// <param name="metadata">Whether to print authored WAVE metadata; candidate metadata remains unknown.</param>
    /// <param name="includeEncoded">Whether the existing shared filename policy admits additional unprobed candidates.</param>
    /// <param name="cancellationToken">Cancels discovery, metadata reads and staged publication.</param>
    /// <returns>The original command status; copying a candidate does not establish decoder acceptance.</returns>
    /// <remarks>No encoded decoder runs. Candidate counts are separate from parsed WAVE counts and duration.</remarks>
    /// <exception cref="OperationCanceledException">The command is canceled before publication.</exception>
    /// <exception cref="IOException">An uncaught source or publication failure occurs.</exception>
    internal static int Execute(
        string input, string output, bool list, bool metadata, bool includeEncoded,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var directoryInput = Directory.Exists(input);
        string[] files;
        if (directoryInput)
        {
            files = (includeEncoded ? AudioFileIndex.EnumerateSupportedAudio(input, cancellationToken) :
                AudioFileIndex.Enumerate(input, cancellationToken)).ToArray();
        }
        else if (File.Exists(input))
        {
            files = [input];
        }
        else
        {
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Audio.ErrorNotFound"), Markup.Escape(input)));
            return 1;
        }

        var stopwatch = Stopwatch.StartNew();
        var total = 0;
        var failed = 0;
        var duration = TimeSpan.Zero;
        var looping = 0;
        var encoded = 0;
        using var reader = new AudioExportReadSession();
        var plan = new AudioExportPlan(reader, output, StringComparer.Ordinal);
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
                if (source.Length > int.MaxValue)
                    throw new IOException(Strings.GetString("Cli.Audio.TheAudioPayloadExceedsTheSupportedSigned"));
                var reference = new AudioRef
                {
                    Origin = AudioOrigin.LooseFile,
                    SourcePath = file,
                    Name = name,
                    RelativePath = Path.GetRelativePath(input, file),
                    Length = (int)source.Length
                };
                var displayName = directoryInput ? reference.RelativePath : name;
                var request = directoryInput ? plan.Plan(reference) : plan.PlanDirectLoose(reference);

                failed += Report(
                    source, request,
                    displayName, list, metadata, ref total, ref duration, ref looping, cancellationToken);
                continue;
            }

            if (!OmtFile.IsOmt(header[..probed]))
            {
                if (includeEncoded && AudioCandidateFormats.IsEncodedCandidatePath(file))
                {
                    if (source.Length > int.MaxValue)
                        throw new IOException(Strings.GetString("Cli.Audio.TheAudioPayloadExceedsTheSupportedSigned"));
                    var reference = new AudioRef
                    {
                        Origin = AudioOrigin.LooseFile,
                        PayloadKind = AudioPayloadKind.EncodedCandidate,
                        SourcePath = file,
                        Name = Path.GetFileNameWithoutExtension(file),
                        RelativePath = Path.GetRelativePath(input, file),
                        Length = (int)source.Length
                    };
                    var displayName = directoryInput ? reference.RelativePath : Path.GetFileName(file);
                    AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Audio.UnprobedEncodedCandidateBytesCodecDurationAnd"), Markup.Escape(displayName), source.Length));
                    if (!list)
                        AudioExportOperation.Execute(directoryInput ? plan.Plan(reference) : plan.PlanDirectLoose(reference),
                            cancellationToken);
                    encoded++;
                    continue;
                }
                if (!directoryInput)
                {
                    AnsiConsole.MarkupLine(
                        string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Audio.ErrorIsNotARIFFWAVEOr"), Markup.Escape(input)));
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
                string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Audio.SoundS"), Markup.Escape(Path.GetFileName(file)), entries.Count));

            plan.ReserveContainer(file);
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var reference = new AudioRef
                {
                    Origin = AudioOrigin.LiveChunk,
                    SourcePath = file,
                    Name = entry.Name,
                    ChunkId = entry.Id,
                    Offset = (int)entry.Offset,
                    Length = (int)entry.Size
                };
                using var payload = reader.OpenRead(reference);
                failed += Report(payload, plan.Plan(reference), entry.Name, list, metadata,
                    ref total, ref duration, ref looping, cancellationToken);
            }
            plan.ReleaseContainerNames(file);
        }

        stopwatch.Stop();

        var verb = list ? Strings.GetString("Cli.Audio.Listed") : Strings.GetString("Cli.Audio.Extracted");
        AnsiConsole.MarkupLine(
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Audio.SoundSMinTotalLoopingInS"), verb, total, (failed > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Audio.Failed"), failed) : ""), duration.TotalMinutes, looping, (encoded > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Audio.UnprobedEncodedCandidateS"), encoded) : ""), stopwatch.Elapsed.TotalSeconds));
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
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Audio.SBytes"), Markup.Escape(displayName), wave.Format.Describe(), wave.Duration.TotalSeconds, payload.Length, codec));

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
                string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Audio.Loop"), loop.Start, loop.End, seconds, (loop.IsInfinite ? Strings.GetString("Cli.Audio.Forever") : $"x{loop.PlayCount}")));
        }

        foreach (var cue in wave.Cues)
        {
            var label = string.IsNullOrEmpty(cue.Label) ? "" : $" \"{Markup.Escape(cue.Label)}\"";
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Audio.Cue"), cue.Id, cue.Position, label));
        }

        foreach (var (tag, value) in wave.Info)
        {
            AnsiConsole.MarkupLine($"      [grey]{Markup.Escape(tag)}[/] {Markup.Escape(value)}");
        }
    }
}
