using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Maps;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>Captures one bounded immutable source-alpha mask for each decoded image used by a composition.</summary>
/// <remarks>The cache exists only while composing. Placements retain masks without retaining the decoded RGBA
/// buffers. Repeated art shares coverage but never shares its original body occurrence identity.</remarks>
internal sealed class SceneRasterCoverageCache
{
    /// <summary>The explicit inspection fallback explanation when unique masks reach the composition budget.</summary>
    internal const string BudgetOmission = "source-alpha coverage exceeds the composition byte budget";
    private readonly Dictionary<CanvasImage, MapRasterCoverage?> _coverage = new(ReferenceEqualityComparer.Instance);
    private readonly long _maximumBytes;
    private long _retainedBytes;

    /// <summary>Admits an aggregate mask budget no larger than the Shared map provider's limit.</summary>
    /// <param name="maximumBytes">The maximum unique two-bit coverage bytes retained by this composition.</param>
    internal SceneRasterCoverageCache(long maximumBytes = MapRasterInspection.MaximumCoverageBytes)
    {
        if (maximumBytes is < 0 or > MapRasterInspection.MaximumCoverageBytes)
            throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        _maximumBytes = maximumBytes;
    }

    /// <summary>Packs the actual decoded pixels without allocating another color buffer.</summary>
    /// <param name="image">The same unmodified source image passed to source-over compositing.</param>
    /// <param name="cancellationToken">Cancels before lookup and during Shared mask creation.</param>
    /// <returns>The shared immutable mask, or null for an explicitly disclosed budget fallback.</returns>
    internal MapRasterCoverage? Capture(CanvasImage image, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        cancellationToken.ThrowIfCancellationRequested();
        if (_coverage.TryGetValue(image, out var existing)) return existing;
        var required = checked(((long)image.Width * image.Height + 3) / 4);
        MapRasterCoverage? result = null;
        if (required <= _maximumBytes - _retainedBytes)
        {
            result = MapRasterCoverage.Create(new DecodedImage(image.Width, image.Height, image.Rgba),
                _maximumBytes - _retainedBytes, cancellationToken);
            _retainedBytes += result.StorageBytes;
        }
        _coverage.Add(image, result);
        return result;
    }
}
