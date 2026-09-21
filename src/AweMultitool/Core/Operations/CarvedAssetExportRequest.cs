using AweMultitool.Core.Formats.Archives;
using Microsoft.Win32.SafeHandles;

namespace AweMultitool.Core.Operations;

/// <summary>Captures a recovered occurrence and its independently selected output directory.</summary>
/// <param name="Source">The borrowed container handle; its owner keeps it open until execution finishes.</param>
/// <param name="Asset">The validated container-relative range and recovery identity.</param>
/// <param name="OutputDirectory">The destination for the occurrence's established suggested filename.</param>
/// <remarks>No source bytes or browser state are copied. Source contents must remain stable during execution.</remarks>
internal sealed record CarvedAssetExportRequest(SafeFileHandle Source, CarvedAsset Asset, string OutputDirectory);
