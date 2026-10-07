using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Core.Operations;

/// <summary>Captures one image occurrence and the independent state shared only by its serialized export batch.</summary>
/// <param name="Reference">The selected source occurrence, independent of later browser selection.</param>
/// <param name="OutputRoot">The destination selected for this batch.</param>
/// <param name="Sources">The borrowed batch-local decoder cache, owning at most one opened container handle.</param>
/// <param name="TakenNames">The batch-local case-insensitive collision set, used in original input order.</param>
/// <param name="PreparedImage">Optional captured preview pixels; no source reread is needed for this item.</param>
/// <param name="SkipExpectedFailures">Preserves legacy false results when true; false lets shared recoverable jobs retain each original failure.</param>
/// <param name="Subresource">Optional zero-based displayed frame and mip identity. Requires prepared pixels and adds an explicit suffix; null retains legacy output naming.</param>
/// <remarks>The batch owner disposes the cache only after the job and its decoder work drain. Requests from one batch must not execute concurrently.</remarks>
internal sealed record TextureExportRequest(CanvasRef Reference, string OutputRoot,
    TextureSourceCache Sources, HashSet<string> TakenNames, CanvasImage? PreparedImage = null,
    bool SkipExpectedFailures = true, (int FrameIndex, int MipLevel)? Subresource = null);
