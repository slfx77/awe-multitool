using AweMultitool.Core.Formats.Archives;
using Microsoft.Win32.SafeHandles;

namespace AweMultitool.Core.Operations;

/// <summary>Captures one recovered canvas without reopening or taking ownership of its scanned source.</summary>
/// <param name="Source">The borrowed scan handle, kept open and unchanged until preparation finishes.</param>
/// <param name="Asset">The exact canvas occurrence and container-relative bounded range.</param>
internal sealed record CarvedCanvasPreviewRequest(SafeFileHandle Source, CarvedAsset Asset);
