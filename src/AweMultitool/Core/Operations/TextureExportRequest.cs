using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Core.Operations;

/// <summary>Captures one image occurrence and the independent state shared only by its serialized export batch.</summary>
/// <param name="Reference">The selected source occurrence, independent of later browser selection.</param>
/// <param name="OutputRoot">The destination selected for this batch.</param>
/// <param name="Sources">A batch-local managed decoder cache, holding at most one container.</param>
/// <param name="TakenNames">The batch-local case-insensitive collision set, used in original input order.</param>
/// <param name="PreparedImage">Optional captured preview pixels; no source reread is needed for this item.</param>
/// <remarks>The state is borrowed until the job retires. Requests from one batch must not execute concurrently.</remarks>
internal sealed record TextureExportRequest(CanvasRef Reference, string OutputRoot,
    TextureSourceCache Sources, HashSet<string> TakenNames, CanvasImage? PreparedImage = null);
