using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Playback;

namespace AweMultitool.Core.Operations;

/// <summary>Prepares an exact loose, live-container or recovered sound using bounded shared file copying.</summary>
internal sealed class AudioPreviewOperation : IExecutableOperation<AudioRef, AudioPreviewSelection>
{
    /// <summary>Copies the captured source range, then parses WAVE metadata or retains an encoded candidate for decoder admission.</summary>
    /// <param name="request">The exact source occurrence; its caller retains the browser source lease.</param>
    /// <param name="cancellationToken">Cancels source reads, preparation and metadata traversal.</param>
    /// <returns>A caller-owned selection with independent temporary-file ownership.</returns>
    /// <exception cref="IOException">The occurrence is truncated, unreadable or cannot be prepared.</exception>
    /// <exception cref="InvalidDataException">A WAVE occurrence does not pass its existing metadata reader.</exception>
    /// <exception cref="ArgumentException">An encoded candidate lacks an eligible loose source extension.</exception>
    /// <exception cref="OperationCanceledException">The selected source was replaced or canceled.</exception>
    public Task<AudioPreviewSelection> ExecuteAsync(AudioRef request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => PrepareAsync(request, cancellationToken), cancellationToken);
    }

    /// <summary>Keeps file opening and metadata parsing off the GUI thread and releases every unadopted file.</summary>
    /// <param name="reference">The captured source range, preserving container occurrence identity.</param>
    /// <param name="token">The current selection's lifetime.</param>
    /// <returns>The original-file owner and matching metadata after all source cursors have closed.</returns>
    private static async Task<AudioPreviewSelection> PrepareAsync(AudioRef reference, CancellationToken token)
    {
        using var reader = new AudioExportReadSession();
        using var input = reader.OpenRead(reference);
        var extension = AudioExportLayout.FileExtension(reference);
        return await PrepareStreamAsync(input, extension, reference.Length,
            reference.PayloadKind == AudioPayloadKind.EncodedCandidate, token).ConfigureAwait(false);
    }

    /// <summary>Prepares one borrowed exact stream through the existing bounded copy and WAVE metadata path.</summary>
    /// <param name="input">A readable range owned and disposed by the caller after this method completes.</param>
    /// <param name="extension">The original encoded suffix, or .wav for a validated WAVE occurrence.</param>
    /// <param name="length">The exact captured byte count, checked during streaming preparation.</param>
    /// <param name="encodedCandidate">True only for existing loose encoded candidates that await native admission.</param>
    /// <param name="token">Cancels copying, metadata reads and ownership transfer.</param>
    /// <returns>The independently owned immutable file and any matching WAVE metadata.</returns>
    internal static async Task<AudioPreviewSelection> PrepareStreamAsync(Stream input, string extension, long length,
        bool encodedCandidate, CancellationToken token)
    {
        var prepared = await PreparedMediaFile.CreateAsync(input, extension, length,
            cancellationToken: token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            if (encodedCandidate)
                return new AudioPreviewSelection(prepared);
            using var metadata = System.IO.File.OpenRead(prepared.FilePath);
            var wave = WaveFile.Read(metadata, token);
            token.ThrowIfCancellationRequested();
            return new AudioPreviewSelection(prepared, wave);
        }
        catch
        {
            await prepared.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
