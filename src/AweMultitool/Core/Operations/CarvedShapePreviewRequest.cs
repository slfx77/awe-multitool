using AweMultitool.Core.Formats.Archives;
using Microsoft.Win32.SafeHandles;

namespace AweMultitool.Core.Operations;

/// <summary>Captures one recovered shape without reopening its path or taking ownership of the scan handle.</summary>
/// <param name="Source">The original handle, borrowed until preparation completely drains.</param>
/// <param name="Asset">The exact recovered shape and its container-relative range.</param>
/// <param name="SourceIdentity">The scan's original source identity, used only for metadata, never for opening input.</param>
internal sealed record CarvedShapePreviewRequest(SafeFileHandle Source, CarvedAsset Asset, string SourceIdentity);
