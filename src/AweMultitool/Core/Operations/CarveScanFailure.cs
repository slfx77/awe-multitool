namespace AweMultitool.Core.Operations;

/// <summary>Retains an expected source failure while other independent containers remain usable.</summary>
/// <param name="SourcePath">The original source path that failed opening or scanning.</param>
/// <param name="Error">The unchanged source exception, available for native and command reporting.</param>
internal sealed record CarveScanFailure(string SourcePath, Exception Error);
