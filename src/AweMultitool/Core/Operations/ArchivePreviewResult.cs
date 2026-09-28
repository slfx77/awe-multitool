using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Operations;

/// <summary>Returns an owned model, decoded image pixels or admitted media metadata with an optional WAVE waveform factory.</summary>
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
    MediaFileMetadata? MediaMetadata = null)
{
    /// <summary>Gets a source-independent GLB preparation with exact inspection identity or an explicit unsupported-feature reason.</summary>
    internal ModelPreviewPreparation? Model { get; init; }

    /// <summary>Gets the actual authored DDS level represented by Image, or zero for ordinary previews.</summary>
    internal int Level { get; init; }

    /// <summary>Gets validated stored DDS extents; absent or rejected chains do not acquire generated levels.</summary>
    internal DdsMipChainInfo? Mips { get; init; }

    /// <summary>Gets a nonfatal strict-chain failure that leaves the tolerant top-level pixels available.</summary>
    internal string? MipDiagnostic { get; init; }

    /// <summary>Gets the explicitly decoded ordinary image frame, independent of DDS mip identity.</summary>
    internal int FrameIndex { get; init; }

    /// <summary>Gets the bounded stored-frame prefix admitted by Shared; DDS and canvases do not expose fabricated frames.</summary>
    internal ImageFrameInspection? Frames { get; init; }

    /// <summary>Gets a nonfatal discovery limitation or malformed-tail failure that preserves the displayed frame.</summary>
    internal string? FrameDiagnostic { get; init; }
}
