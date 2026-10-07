using AweMultitool.Core.Formats.Archives;
using Microsoft.Win32.SafeHandles;

namespace AweMultitool.Core.Operations;

/// <summary>Captures a recovered WAVE occurrence without reopening its source or taking the scan's ownership.</summary>
/// <param name="Source">The original borrowed scan handle, retained until preparation finishes.</param>
/// <param name="Asset">The exact recovered WAVE and container-relative bounded range.</param>
internal sealed record CarvedWavePreviewRequest(SafeFileHandle Source, CarvedAsset Asset);
