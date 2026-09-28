using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Core.Operations;

/// <summary>Captures an immutable prepared archive entry, original identity and bounded preview limits.</summary>
/// <remarks>The caller owns the prepared file and keeps it unchanged until this operation and any returned waveform readers finish.
/// Source-byte admission, materialization and playback ownership remain with the caller.</remarks>
internal sealed class ArchivePreviewRequest
{
    /// <summary>Borrows an existing prepared file without opening or taking ownership of it.</summary>
    /// <param name="preparedPath">The immutable materialized entry used for native playback or image decoding.</param>
    /// <param name="maximumPreviewPixels">The positive maximum decoded image area admitted by the caller.</param>
    /// <param name="inspectNativeMedia">Optional platform admission over the same borrowed immutable file, used only
    /// when it is neither an existing WAVE nor a recognized image. The delegate must drain its readers before returning.</param>
    /// <param name="maximumImageBytes">Optional positive encoded-image limit. Null preserves direct callers' existing
    /// pixel-only image admission. The limit never applies to WAVE or inputs admitted by the native media inspector.</param>
    /// <param name="mipLevel">Zero for the existing preview, or an explicitly selected authored DDS level.</param>
    /// <param name="frameIndex">Zero for the existing first-frame preview, or an explicitly selected stored image frame.</param>
    /// <param name="maximumImageFrames">Positive metadata/frame-discovery ceiling for ordinary images.</param>
    /// <param name="maximumDecodedFrameBytes">Positive decoded-prefix, scratch and returned-RGBA budget for ordinary frame
    /// inspection and selection. The existing first-frame preview retains its independent per-image pixel limit.</param>
    /// <param name="displayName">Original entry label for a model, independent of the temporary prepared filename.</param>
    /// <param name="sourceIdentity">Stable original source and occurrence identity for model inspection.</param>
    /// <param name="maximumModelBytes">Positive encoded GLB ceiling, checked before allocating its retained bytes.</param>
    /// <exception cref="ArgumentNullException">The prepared path is null.</exception>
    /// <exception cref="ArgumentException">The prepared path is empty or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A limit is not positive, or a mip/frame index is negative.</exception>
    public ArchivePreviewRequest(string preparedPath, long maximumPreviewPixels,
        Func<string, CancellationToken, Task<MediaFileMetadata>>? inspectNativeMedia = null,
        long? maximumImageBytes = null, int mipLevel = 0, int frameIndex = 0,
        int maximumImageFrames = 256, long maximumDecodedFrameBytes = 256L * 1024 * 1024,
        string? displayName = null, string? sourceIdentity = null, long maximumModelBytes = 256L * 1024 * 1024)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(preparedPath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumPreviewPixels);
        ArgumentOutOfRangeException.ThrowIfNegative(mipLevel);
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumImageFrames);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumDecodedFrameBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumModelBytes);
        if (maximumImageBytes is <= 0)
            throw new ArgumentOutOfRangeException(nameof(maximumImageBytes),
                "The encoded-image limit must be positive.");
        PreparedPath = preparedPath;
        MaximumPreviewPixels = maximumPreviewPixels;
        InspectNativeMedia = inspectNativeMedia;
        MaximumImageBytes = maximumImageBytes;
        MipLevel = mipLevel;
        FrameIndex = frameIndex;
        MaximumImageFrames = maximumImageFrames;
        MaximumDecodedFrameBytes = maximumDecodedFrameBytes;
        DisplayName = displayName ?? Path.GetFileName(preparedPath);
        SourceIdentity = sourceIdentity ?? preparedPath;
        MaximumModelBytes = maximumModelBytes;
    }

    /// <summary>Gets the caller-owned prepared file; this request neither deletes nor rewrites it.</summary>
    public string PreparedPath { get; }

    /// <summary>Gets the largest decoded image area permitted before pixel allocation.</summary>
    public long MaximumPreviewPixels { get; }

    /// <summary>Gets the optional encoded-image byte ceiling, independent of media input and decoded-pixel admission.</summary>
    public long? MaximumImageBytes { get; }

    /// <summary>Gets the authored DDS preview level; exporting the original entry remains independent.</summary>
    public int MipLevel { get; }

    /// <summary>Gets the explicitly selected ordinary image frame; original-entry exports remain independent.</summary>
    public int FrameIndex { get; }

    /// <summary>Gets the positive maximum frame count admitted by metadata discovery.</summary>
    public int MaximumImageFrames { get; }

    /// <summary>Gets the aggregate retained-frame, scratch and returned-RGBA byte budget for explicit frame selection.</summary>
    public long MaximumDecodedFrameBytes { get; }

    /// <summary>Gets the model's original display label rather than a materialization-generated filename.</summary>
    public string DisplayName { get; }

    /// <summary>Gets the original source and occurrence identity; display names are not model identity keys.</summary>
    public string SourceIdentity { get; }

    /// <summary>Gets the largest encoded GLB admitted before retained-byte allocation and bounded Shared import.</summary>
    public long MaximumModelBytes { get; }

    /// <summary>Gets optional native admission without importing platform decoder implementations into portable processing.</summary>
    public Func<string, CancellationToken, Task<MediaFileMetadata>>? InspectNativeMedia { get; }
}
