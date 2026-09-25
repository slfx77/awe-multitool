using System.Text.Json;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Diagnostics;

/// <summary>Checks actual cabinet thumbnails through AWE's existing gallery, without selecting a preview or creating a player.</summary>
/// <remarks>Set AWEMULTITOOL_ARCHIVE_MEDIA_PROBE to an absolute JSON receipt path and launch with a synthetic
/// IS5 data1.hdr or its folder containing windows.mp4 and fallback.vid (NUT bytes). A sibling replacement/data1.hdr
/// contains replacement.txt. The external fixture follows CabinetFixture's
/// independently authored layout; this route never writes or copies media and restores the prior gallery mode.</remarks>
internal static class ArchiveMediaProbe
{
    private static readonly string? ReportPath = Environment.GetEnvironmentVariable("AWEMULTITOOL_ARCHIVE_MEDIA_PROBE");
    private static readonly string[] ExpectedNames = ["windows.mp4", "fallback.vid"];
    private static bool _started;

    /// <summary>Whether this process explicitly requested the real Archive consumer check.</summary>
    internal static bool IsEnabled => !string.IsNullOrWhiteSpace(ReportPath);
    /// <summary>The opt-in process result, consumed only after the normal native window closes.</summary>
    internal static int? ExitCode { get; private set; }

    /// <summary>Realizes production tiles, observes their shared metadata/posters, replaces the source and drains normal owners.</summary>
    /// <param name="window">The existing source and window lifetime owner.</param><param name="archive">The actual retained Archive pane.</param>
    /// <param name="showAssets">Selects the existing shared Assets destination.</param><param name="close">Requests coordinated native closure.</param>
    /// <param name="startupFailure">An earlier failure preserved before any probe action.</param>
    /// <returns>Completion after a durable result and the normal close request.</returns>
    internal static async Task RunAsync(MainWindow window, ArchiveTab archive, Action showAssets,
        Func<Task> close, Exception? startupFailure = null)
    {
        if (!IsEnabled || _started) return;
        _started = true;
        ExitCode = 1;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        List<string> checks = [];
        List<string> observations = [];
        Exception? failure = startupFailure;
        var originalMode = archive.MediaProbeViewMode;
        ArchiveGalleryItem[] tiles = [];
        try
        {
            if (failure is not null) throw failure;
            if (!Path.IsPathFullyQualified(ReportPath!)) throw new ArgumentException("The Archive probe receipt path must be absolute.");
            if (window.Workspace.Archive is null && window.Workspace.Folder is { } folder)
                await window.Workspace.OpenSourceAsync(Path.Combine(folder, "data1.hdr"), cancellationToken: deadline.Token);
            if (window.Workspace.Archive is null) throw new InvalidOperationException("The Archive probe requires a startup cabinet source.");
            var sourceDirectory = Path.GetDirectoryName(window.Workspace.SourcePath!)!;
            showAssets();
            archive.MediaProbeViewMode = BrowserViewMode.Thumbnails;
            tiles = archive.SnapshotMediaProbeTiles().OrderBy(tile => tile.DisplayName, StringComparer.Ordinal).ToArray();
            Require(tiles.Length == 2 && ExpectedNames.All(name => tiles.Any(tile => tile.DisplayName == name)),
                "actual-cabinet-records-present", checks);
            Require(archive.MediaProbeHasNoPreview, "tile-realization-has-no-preview-selection", checks);
            await WaitAsync(() => tiles.All(tile => tile.IsRealized && tile.Thumbnail is not null && tile.MediaMetadata is not null),
                "actual native gallery metadata and posters", deadline.Token);
            foreach (var tile in tiles)
            {
                var metadata = tile.MediaMetadata!;
                var expectedWidth = tile.DisplayName == "windows.mp4" ? 96 : 64;
                var expectedHeight = tile.DisplayName == "windows.mp4" ? 64 : 48;
                Require(metadata.VideoTrackCount == 1 && metadata.AudioTrackCount == 0 &&
                    metadata.VideoWidth == expectedWidth && metadata.VideoHeight == expectedHeight &&
                    tile.ThumbnailWidth > 0 && tile.ThumbnailHeight > 0, "poster-and-video-metadata-" + tile.DisplayName, checks);
                observations.Add(tile.DisplayName + ": " + tile.PresentationMetadata);
            }
            Require(archive.MediaProbeHasNoPreview, "both-posters-produced-without-interactive-playback", checks);
            var replacement = Path.GetFullPath(Path.Combine(sourceDirectory, "..", "replacement", "data1.hdr"));
            await window.Workspace.OpenSourceAsync(replacement, cancellationToken: deadline.Token);
            await archive.MediaProbeRetirement.WaitAsync(deadline.Token);
            var current = archive.SnapshotMediaProbeTiles();
            Require(current.Length == 1 && current[0].DisplayName == "replacement.txt" &&
                current.All(tile => !tiles.Contains(tile)) && archive.MediaProbeHasNoPreview,
                "source-replacement-drains-thumbnail-owner-and-detaches-catalog", checks);
            await WaitAsync(() => tiles.All(tile => !tile.IsRealized && tile.Thumbnail is null),
                "retired tile bitmap release", deadline.Token);
            checks.Add("retired-native-bitmaps-released");
        }
        catch (Exception error)
        {
            failure = error;
            observations.AddRange(tiles.Select(tile => tile.DisplayName + ": " + tile.PresentationMetadata));
        }
        finally
        {
            archive.MediaProbeViewMode = originalMode;
            try { await window.DisposeAsync(); checks.Add("normal-window-owners-drained"); }
            catch (Exception cleanup) { failure = failure is null ? cleanup : new AggregateException(failure, cleanup); }
            ExitCode = failure is null ? 0 : 1;
            try { await WriteReceiptAsync(checks, observations, failure); }
            catch (Exception reporting)
            {
                ExitCode = 1;
                await Console.Error.WriteLineAsync("Archive media receipt failed: " + reporting);
            }
            await close();
        }
    }

    /// <summary>Waits for native layout/publication within the probe's one deadline, without driving media timing.</summary>
    /// <param name="ready">The production UI state to observe.</param><param name="stage">The bounded acceptance step.</param>
    /// <param name="token">The probe deadline.</param><returns>Completion after the measured state becomes true.</returns>
    private static async Task WaitAsync(Func<bool> ready, string stage, CancellationToken token)
    {
        try { while (!ready()) await Task.Delay(25, token); }
        catch (OperationCanceledException error) { throw new TimeoutException("Archive media probe timed out during " + stage, error); }
    }

    /// <summary>Records only completed measured conditions.</summary>
    /// <param name="condition">The actual consumer result.</param><param name="name">Its invariant receipt name.</param>
    /// <param name="checks">Receives the successful condition.</param>
    private static void Require(bool condition, string name, List<string> checks)
    {
        if (!condition) throw new InvalidOperationException("Archive media requirement failed: " + name);
        checks.Add(name);
    }

    /// <summary>Flushes bounded metadata and failures without reflection serialization or retained media payloads.</summary>
    /// <param name="checks">Completed conditions.</param><param name="observations">The two production tooltip transcripts.</param>
    /// <param name="failure">An operation or retirement failure, or null on success.</param><returns>Receipt flush completion.</returns>
    private static async Task WriteReceiptAsync(List<string> checks, List<string> observations, Exception? failure)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath!)!);
        await using var output = new FileStream(ReportPath!, FileMode.Create, FileAccess.Write, FileShare.Read, 4096, FileOptions.Asynchronous);
        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteString("probe", "awe-archive-media");
        writer.WriteBoolean("success", failure is null);
        writer.WriteNumber("completedChecks", checks.Count);
        writer.WriteStartArray("checks");
        foreach (var check in checks) writer.WriteStringValue(check);
        writer.WriteEndArray();
        writer.WriteStartArray("observations");
        foreach (var item in observations) writer.WriteStringValue(item);
        writer.WriteEndArray();
        writer.WriteString("failure", failure?.ToString());
        writer.WriteEndObject();
        await writer.FlushAsync();
    }
}
