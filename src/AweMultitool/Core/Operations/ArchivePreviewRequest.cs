using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Core.Operations;

/// <summary>Captures an immutable prepared archive entry and the caller's image-specific limits.</summary>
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
    /// <exception cref="ArgumentNullException">The prepared path is null.</exception>
    /// <exception cref="ArgumentException">The prepared path is empty or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The pixel limit or supplied encoded-image limit is not positive, or the mip level is negative.</exception>
    public ArchivePreviewRequest(string preparedPath, long maximumPreviewPixels,
        Func<string, CancellationToken, Task<MediaFileMetadata>>? inspectNativeMedia = null,
        long? maximumImageBytes = null, int mipLevel = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(preparedPath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumPreviewPixels);
        ArgumentOutOfRangeException.ThrowIfNegative(mipLevel);
        if (maximumImageBytes is <= 0)
            throw new ArgumentOutOfRangeException(nameof(maximumImageBytes),
                "The encoded-image limit must be positive.");
        PreparedPath = preparedPath;
        MaximumPreviewPixels = maximumPreviewPixels;
        InspectNativeMedia = inspectNativeMedia;
        MaximumImageBytes = maximumImageBytes;
        MipLevel = mipLevel;
    }

    /// <summary>Gets the caller-owned prepared file; this request neither deletes nor rewrites it.</summary>
    public string PreparedPath { get; }

    /// <summary>Gets the largest decoded image area permitted before pixel allocation.</summary>
    public long MaximumPreviewPixels { get; }

    /// <summary>Gets the optional encoded-image byte ceiling, independent of media input and decoded-pixel admission.</summary>
    public long? MaximumImageBytes { get; }

    /// <summary>Gets the authored DDS preview level; exporting the original entry remains independent.</summary>
    public int MipLevel { get; }

    /// <summary>Gets optional native admission without importing platform decoder implementations into portable processing.</summary>
    public Func<string, CancellationToken, Task<MediaFileMetadata>>? InspectNativeMedia { get; }
}
