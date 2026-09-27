using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Audio;
using Slfx77.Multitool.Core.Caching;

namespace AweMultitool.Core.Formats.Audio;

/// <summary>Admits immutable prepared WAVE files to the shared normalized PCM decoder.</summary>
/// <remarks>The application keeps prepared content immutable after admission. Each decoder has an
/// independent cursor; no playback stream is shared and no new whole-payload copy is required.
/// Compressed and extensible formats require their own verified adapters and remain unavailable here.</remarks>
internal static class WavePcmSourceAdapter
{
    /// <summary>Defers persistent envelope lookup for the exact final native-playback bytes.</summary>
    /// <param name="preparedPath">Immutable original, loop-rendered or dialogue WAVE retained by the native input.</param>
    /// <returns>A background cache request, or null if this platform supplies no usable per-user location.</returns>
    /// <remarks>All synthesis and loop choices are already baked into this file. The shared PCM interpretation
    /// revision remains explicit; temporary filenames and source generations never enter its identity.</remarks>
    internal static AudioWaveformCacheRequest? CreateCacheRequest(string preparedPath)
    {
        try
        {
            return AudioWaveformCacheRequest.FromPreparedFile(
                ApplicationCacheLocation.GetDirectory("AweMultitool", "Waveforms"), preparedPath, "shared.pcm-wave.v1");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Admits a retained prepared file without loading or retaining its sample payload.</summary>
    /// <param name="preparedPath">An immutable prepared WAVE file whose owner outlives every decoder.</param>
    /// <param name="cancellationToken">Cancels header inspection before any factory is published.</param>
    /// <returns>A factory opening independent shared PCM cursors, or null for unsupported or malformed metadata.</returns>
    /// <remarks>The media session must drain the factory's decoders before releasing the prepared file.
    /// The shared reader seeks over data and unrelated chunks. This removes a second whole-file allocation;
    /// the source adapter may still have buffered the original archive record during materialization.</remarks>
    /// <exception cref="IOException">The prepared file cannot be opened or read.</exception>
    /// <exception cref="OperationCanceledException">The preparation lifetime was canceled.</exception>
    internal static async ValueTask<Func<CancellationToken, ValueTask<IAudioSource>>?> TryCreateFileFactoryAsync(
        string preparedPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(preparedPath);
        cancellationToken.ThrowIfCancellationRequested();
        await using var stream = OpenPreparedFile(preparedPath);
        try { _ = await PcmWaveReader.ReadAsync(stream, cancellationToken).ConfigureAwait(false); }
        catch (Exception failure) when (failure is InvalidDataException or NotSupportedException or EndOfStreamException)
        {
            return null;
        }
        cancellationToken.ThrowIfCancellationRequested();
        return token => OpenFileAsync(preparedPath, token);
    }

    /// <summary>Opens a private file cursor, transferring it only after the shared container reader succeeds.</summary>
    /// <param name="path">The same immutable prepared file retained by the owning media session.</param>
    /// <param name="token">Cancels admission and sample-stream preparation.</param>
    /// <returns>An owned decoder whose disposal closes this cursor without touching native playback.</returns>
    private static async ValueTask<IAudioSource> OpenFileAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var stream = OpenPreparedFile(path);
        try { return await PcmWaveReader.OpenAsync(stream, cancellationToken: token).ConfigureAwait(false); }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Creates an asynchronous read-only cursor while preventing cooperative writes to retained playback bytes.</summary>
    /// <param name="path">The independently owned prepared file; this helper never deletes it.</param>
    /// <returns>A caller-owned file stream with a fixed-size managed buffer.</returns>
    private static FileStream OpenPreparedFile(string path) => new(path, FileMode.Open, FileAccess.Read,
        FileShare.Read, bufferSize: 4096, options: FileOptions.Asynchronous | FileOptions.SequentialScan);
}
