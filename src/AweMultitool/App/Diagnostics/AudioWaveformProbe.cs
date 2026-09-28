using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.WinUI.Playback;
using Windows.Media.Playback;

namespace AweMultitool.Diagnostics;

/// <summary>Runs an explicit native consumer check through AWE's retained Audio and Textures panes.</summary>
/// <remarks>Set AWEMULTITOOL_AUDIO_WAVEFORM_PROBE to an absolute JSON receipt path and launch with a folder
/// containing cached-tone.wav: a four-second, 16-kHz mono PCM or MP3-in-WAVE fixture. The check creates a unique
/// report-adjacent cache and empty source folder; it never copies input media or clears existing application caches.</remarks>
internal static class AudioWaveformProbe
{
    private static readonly string? ReportPath = Environment.GetEnvironmentVariable("AWEMULTITOOL_AUDIO_WAVEFORM_PROBE");
    private static readonly string RunId = Guid.NewGuid().ToString("N");
    private static string? _cacheDirectory;
    private static bool _started;

    /// <summary>Whether this process explicitly opted into the consumer check; ordinary application launches remain unchanged.</summary>
    internal static bool IsEnabled => !string.IsNullOrWhiteSpace(ReportPath);

    /// <summary>The result used only by the opt-in GUI entry point after ordinary coordinated window closure.</summary>
    internal static int? ExitCode { get; private set; }

    /// <summary>Uses normal application persistence unless the explicit probe requested an independent cold-cache namespace.</summary>
    /// <returns>The production cache configuration, with no cache file or directory opened on the UI thread.</returns>
    internal static MediaWaveformCacheOptions? CreateCacheOptions()
    {
        if (!IsEnabled) return MediaWaveformCacheOptions.ForApplication("AweMultitool");
        if (!Path.IsPathFullyQualified(ReportPath!)) throw new ArgumentException("The waveform probe receipt path must be absolute.");
        _cacheDirectory ??= Path.Combine(Path.GetDirectoryName(ReportPath!)!, "waveform-cache-" + RunId);
        return new MediaWaveformCacheOptions(_cacheDirectory);
    }

    /// <summary>Exercises the actual catalog selection, native clock, shared waveform worker and source retirement.</summary>
    /// <param name="window">The existing window and browser owner.</param><param name="audio">Its retained Audio pane.</param>
    /// <param name="navigate">Selects a registered route through the shared shell.</param><param name="close">Requests normal coordinated native closure.</param>
    /// <param name="startupFailure">An earlier startup failure, retained before attempting any probe action.</param>
    /// <returns>Completion after a durable result and the normal close request; no independent media owner is created.</returns>
    internal static async Task RunAsync(MainWindow window, AudioTab audio, Action<string> navigate,
        Func<Task> close, Exception? startupFailure = null)
    {
        if (!IsEnabled || _started) return;
        _started = true;
        ExitCode = 1;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = deadline.Token;
        using var diagnostics = new ConsoleTraceListener(useErrorStream: true);
        Trace.Listeners.Add(diagnostics);
        List<string> checks = [];
        Dictionary<string, string?> observations = new(StringComparer.Ordinal);
        Exception? failure = startupFailure;
        Exception? playbackFailure = null;
        string? coldPath = null;
        string? warmPath = null;
        EventHandler<Exception> onFailure = (_, error) => playbackFailure = error;
        audio.WaveformProbeSession.FailureReported += onFailure;
        try
        {
            if (failure is not null) throw failure;
            var source = window.Workspace.Folder ?? throw new InvalidOperationException("The probe requires a startup source folder.");
            observations["source"] = source;
            observations["cacheDirectory"] = _cacheDirectory;
            Require(!Directory.Exists(_cacheDirectory), "isolated-cache-starts-empty", checks);
            navigate("Audio");
            await WaitAsync(() => audio.WaveformProbePreview.IsPresentationActive &&
                audio.TrySelectWaveformProbeInput("cached-tone.wav"), "catalog selection", audio, token);
            await WaitAsync(() => audio.WaveformProbeSession.Player?.PlaybackSession is
                { PlaybackState: MediaPlaybackState.Playing, Position: var position } && position > TimeSpan.Zero,
                "cold native playback", audio, token);
            var formatTag = audio.WaveformProbeFormatTag ??
                throw new InvalidOperationException("The selected fixture has no WAVE format metadata.");
            observations["waveFormatTag"] = formatTag.ToString(CultureInfo.InvariantCulture);
            Require(formatTag is 1 or 3 or 0x55,
                formatTag == 0x55 ? "compressed-mp3-wave-selected" : "pcm-wave-selected", checks);
            coldPath = audio.WaveformProbePreparedPath ?? throw new InvalidOperationException("The selected source has no prepared input.");
            observations["coldPreparedPath"] = coldPath;
            Require(File.Exists(coldPath), "native-playback-retains-prepared-input", checks);
            checks.Add("cold-native-player-clock-advanced");
            await WaitAsync(() => audio.WaveformProbePreview.AudioWaveform.Envelope?.IsFinal == true &&
                audio.WaveformProbeSession.WaveformCacheHit is not null &&
                audio.WaveformProbeSession.IsWaveformPreparationComplete, "cold waveform", audio, token);
            var cold = audio.WaveformProbePreview.AudioWaveform.Envelope!;
            Require(audio.WaveformProbeSession.WaveformCacheHit == false, "cold-waveform-generated", checks);
            Require(cold.SampleRate == 16000 && cold.Channels == 1 && cold.ProcessedFrames > 0 &&
                Enumerable.Range(0, cold.BinCount).Any(bin => cold.GetPeak(bin, 0).Maximum > 0.01f),
                "cold-envelope-retains-nonsilent-mono-pcm", checks);
            observations["coldCacheHit"] = "false";
            observations["processedFrames"] = cold.ProcessedFrames.ToString(CultureInfo.InvariantCulture);
            observations["binCount"] = cold.BinCount.ToString(CultureInfo.InvariantCulture);

            navigate("Textures");
            await WaitAsync(() => !audio.WaveformProbePreview.IsPresentationActive &&
                audio.WaveformProbeSession.Player?.PlaybackSession.PlaybackState != MediaPlaybackState.Playing &&
                audio.WaveformProbeSession.Player?.PlaybackSession.Position == TimeSpan.Zero,
                "pane departure stops and resets playback", audio, token);
            checks.Add("audio-to-textures-stops-and-resets-native-playback");
            Require(File.Exists(coldPath), "pane-departure-retains-selected-input", checks);
            var emptySource = Path.Combine(Path.GetDirectoryName(ReportPath!)!, "empty-source-" + RunId);
            Directory.CreateDirectory(emptySource);
            await window.Workspace.OpenFolderAsync(emptySource, cancellationToken: token);
            await WaitAsync(() => audio.WaveformProbeSession.Player is null && !File.Exists(coldPath),
                "cold source retirement", audio, token);
            checks.Add("source-replacement-drains-and-removes-cold-input");

            await window.Workspace.OpenFolderAsync(source, cancellationToken: token);
            navigate("Audio");
            await WaitAsync(() => audio.WaveformProbePreview.IsPresentationActive &&
                audio.TrySelectWaveformProbeInput("cached-tone.wav"), "warm catalog selection", audio, token);
            await WaitAsync(() => audio.WaveformProbeSession.Player is not null &&
                audio.WaveformProbePreview.AudioWaveform.Envelope?.IsFinal == true &&
                audio.WaveformProbeSession.WaveformCacheHit is not null &&
                audio.WaveformProbeSession.IsWaveformPreparationComplete, "warm waveform", audio, token);
            warmPath = audio.WaveformProbePreparedPath ?? throw new InvalidOperationException("The reopened selection has no prepared input.");
            observations["warmPreparedPath"] = warmPath;
            observations["warmCacheHit"] = audio.WaveformProbeSession.WaveformCacheHit?.ToString();
            Require(!string.Equals(coldPath, warmPath, StringComparison.OrdinalIgnoreCase) && File.Exists(warmPath),
                "reopened-source-uses-independent-prepared-filename", checks);
            Require(audio.WaveformProbeSession.WaveformCacheHit == true, "warm-waveform-restored-from-cache", checks);
            Require(EqualEnvelope(cold, audio.WaveformProbePreview.AudioWaveform.Envelope!),
                "warm-envelope-exactly-matches-cold-envelope", checks);
            await WaitAsync(() => audio.WaveformProbeSession.Player?.PlaybackSession is
                { PlaybackState: MediaPlaybackState.Playing, Position: var position } && position > TimeSpan.Zero,
                "warm native playback", audio, token);
            checks.Add("warm-native-player-clock-advanced");
            await window.Workspace.OpenFolderAsync(emptySource, cancellationToken: token);
            await WaitAsync(() => audio.WaveformProbeSession.Player is null && !File.Exists(warmPath),
                "active warm source retirement", audio, token);
            checks.Add("active-source-replacement-drains-and-removes-warm-input");
            await Task.Delay(150, token);
            Require(audio.WaveformProbeSession.Player is null && audio.WaveformProbePreview.AudioWaveform.Envelope is null,
                "retired-source-cannot-resurrect-playback-or-envelope", checks);
            if (playbackFailure is not null) throw new InvalidOperationException("The production player reported a failure.", playbackFailure);
        }
        catch (Exception error) { failure = error; }
        finally
        {
            observations["cacheUnavailableReason"] = audio.WaveformProbeSession.WaveformCacheUnavailableReason;
            observations["waveformFailure"] = audio.WaveformProbeSession.WaveformFailure?.ToString();
            observations["finalCacheHit"] = audio.WaveformProbeSession.WaveformCacheHit?.ToString();
            observations["playbackFailure"] = playbackFailure?.ToString();
            audio.WaveformProbeSession.FailureReported -= onFailure;
            try
            {
                // Drain through the same window lifetime before destroying its native controls.
                await window.DisposeAsync();
                Require((coldPath is null || !File.Exists(coldPath)) && (warmPath is null || !File.Exists(warmPath)),
                    "window-retirement-leaves-no-prepared-input", checks);
                checks.Add("normal-window-owner-retirement-completed");
            }
            catch (Exception cleanup) { failure = failure is null ? cleanup : new AggregateException(failure, cleanup); }
            ExitCode = failure is null ? 0 : 1;
            try { await WriteReceiptAsync(checks, observations, failure); }
            catch (Exception reporting)
            {
                ExitCode = 1;
                await Console.Error.WriteLineAsync("Audio waveform probe receipt failed: " + reporting);
            }
            Trace.Listeners.Remove(diagnostics);
            await close();
        }
    }

    /// <summary>Waits on actual UI/session state within the one shared probe deadline, preserving useful optional-waveform failure evidence.</summary>
    /// <param name="ready">A UI-thread observation, never a substitute playback timer.</param><param name="stage">The acceptance step.</param>
    /// <param name="audio">The actual pane used for failure diagnostics.</param><param name="token">The bounded probe lifetime.</param>
    /// <returns>Completion when the state is observed.</returns>
    private static async Task WaitAsync(Func<bool> ready, string stage, AudioTab audio, CancellationToken token)
    {
        await Console.Out.WriteLineAsync("Audio waveform probe: " + stage);
        try
        {
            while (!ready())
            {
                if (stage is "cold waveform" or "warm waveform" && audio.WaveformProbeSession.WaveformFailure is { } failure)
                    throw new InvalidOperationException("The independent waveform failed during " + stage, failure);
                await Task.Delay(25, token);
            }
        }
        catch (OperationCanceledException error)
        {
            throw new TimeoutException($"AWE waveform probe timed out during {stage}; cache hit={audio.WaveformProbeSession.WaveformCacheHit}; " +
                $"waveform failure={audio.WaveformProbeSession.WaveformFailure}; player={audio.WaveformProbeSession.Player?.PlaybackSession.PlaybackState}.", error);
        }
    }

    /// <summary>Compares actual generated and cached envelope dimensions, coverage and every per-channel peak.</summary>
    /// <param name="left">The completed cold result.</param><param name="right">The independently restored warm result.</param>
    /// <returns>Whether the two results contain identical waveform data.</returns>
    private static bool EqualEnvelope(AudioWaveformEnvelope left, AudioWaveformEnvelope right)
    {
        if (left.SampleRate != right.SampleRate || left.Channels != right.Channels || left.ProcessedFrames != right.ProcessedFrames ||
            left.FramesPerBin != right.FramesPerBin || left.BinCount != right.BinCount || !right.IsFinal) return false;
        for (var bin = 0; bin < left.BinCount; bin++)
            for (var channel = 0; channel < left.Channels; channel++)
                if (left.GetPeak(bin, channel) != right.GetPeak(bin, channel)) return false;
        return true;
    }

    /// <summary>Records one completed condition or fails the real consumer check.</summary>
    /// <param name="condition">The measured condition.</param><param name="name">Its invariant receipt identifier.</param>
    /// <param name="checks">The bounded completed-check list.</param>
    private static void Require(bool condition, string name, List<string> checks)
    {
        if (!condition) throw new InvalidOperationException("AWE waveform requirement failed: " + name);
        checks.Add(name);
    }

    /// <summary>Writes a compact receipt without reflection serialization or retaining any media payload.</summary>
    /// <param name="checks">Completed measured conditions.</param><param name="observations">Bounded workflow metadata and diagnostics.</param>
    /// <param name="failure">The original operation or retirement failure, or null on success.</param>
    /// <returns>Completion after the result is flushed to its explicit path.</returns>
    private static async Task WriteReceiptAsync(List<string> checks, Dictionary<string, string?> observations, Exception? failure)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath!)!);
        await using var output = new FileStream(ReportPath!, FileMode.Create, FileAccess.Write, FileShare.Read, 4096, FileOptions.Asynchronous);
        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteString("probe", "awe-compressed-waveform");
        writer.WriteBoolean("success", failure is null);
        writer.WriteNumber("completedChecks", checks.Count);
        writer.WriteStartArray("checks");
        foreach (var check in checks) writer.WriteStringValue(check);
        writer.WriteEndArray();
        writer.WriteStartObject("observations");
        foreach (var pair in observations) writer.WriteString(pair.Key, pair.Value);
        writer.WriteEndObject();
        writer.WriteString("failure", failure?.ToString());
        writer.WriteEndObject();
        await writer.FlushAsync();
    }
}
