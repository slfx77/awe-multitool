using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Core.Operations;

/// <summary>Returns decoded image pixels or admitted media metadata with an optional independent WAVE waveform factory.</summary>
/// <param name="Wave">Whether the prepared file was admitted for native WAVE playback.</param>
/// <param name="Image">The decoded image pixels, or null for WAVE playback.</param>
/// <param name="Waveform">A factory over the borrowed immutable file, or null when waveform decoding is unavailable.</param>
/// <param name="MediaMetadata">Verified WAVE or native track metadata; null for image pixels.</param>
/// <remarks>The result does not own the prepared file. Its caller retains that file for native playback and until every
/// independently owned waveform reader has been disposed.</remarks>
internal sealed record ArchivePreviewResult(
    bool Wave,
    CanvasImage? Image,
    Func<CancellationToken, ValueTask<IAudioSource>>? Waveform,
    MediaFileMetadata? MediaMetadata = null);
