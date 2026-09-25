using AweMultitool.Core.Formats.Archives;

namespace AweMultitool.Core.Operations;

/// <summary>Captures an independent recovery input and the existing command's candidate filters.</summary>
/// <param name="Input">One OMT file or a directory searched recursively for OMT files.</param>
/// <param name="Kind">An optional asset kind, applied before duplicate and silence accounting.</param>
/// <param name="IncludeAll">Whether duplicate and silent findings remain in the returned candidates.</param>
internal sealed record CarveScanRequest(string Input, CarvedKind? Kind = null, bool IncludeAll = false);
