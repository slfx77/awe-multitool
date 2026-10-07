using AweMultitool.Core.Formats.Archives;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Prepares the exact recovered WAVE through Audio's existing bounded immutable-file path.</summary>
/// <remarks>Reads only the retained range with an independent cursor. The scan retains its original handle;
/// the result owns only its temporary input, which playback must retain until native and waveform readers drain.</remarks>
internal sealed class CarvedWavePreviewOperation : IExecutableOperation<CarvedWavePreviewRequest, AudioPreviewSelection>
{
    /// <summary>Copies and inspects one captured WAVE off the UI thread without starting playback.</summary>
    /// <param name="request">The original borrowed handle and validated recovered occurrence.</param>
    /// <param name="cancellationToken">Cancels bounded copying, metadata inspection and result transfer.</param>
    /// <returns>A caller-owned immutable input with original WAVE metadata; no samples are decoded here.</returns>
    public Task<AudioPreviewSelection> ExecuteAsync(CarvedWavePreviewRequest request,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => PrepareAsync(request, cancellationToken), cancellationToken);

    /// <summary>Adapts an original source handle to the same prepared-file implementation used by Audio.</summary>
    /// <param name="request">The exact occurrence, never a source pathname to reopen.</param>
    /// <param name="token">Cancellation observed before opening the range and during preparation.</param>
    /// <returns>The complete independent selection after its borrowed range has closed.</returns>
    private static async Task<AudioPreviewSelection> PrepareAsync(CarvedWavePreviewRequest request,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Asset);
        token.ThrowIfCancellationRequested();
        if (request.Asset.Kind != CarvedKind.Wave)
            throw new ArgumentException("Audio preview requires a recovered WAVE.", nameof(request));
        using var input = new ReadOnlyFileRangeStream(request.Source, request.Asset.Offset, request.Asset.Length);
        return await AudioPreviewOperation.PrepareStreamAsync(input, ".wav", request.Asset.Length,
            encodedCandidate: false, token).ConfigureAwait(false);
    }
}
