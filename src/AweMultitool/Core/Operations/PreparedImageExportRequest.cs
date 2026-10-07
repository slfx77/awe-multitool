using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Core.Operations;

/// <summary>Captures successfully decoded authored pixels and an already planned relative PNG name.</summary>
/// <param name="Image">Owned decoded RGBA retained without mutation until the export completes; channel visualization is not included.</param>
/// <param name="RelativeName">The source's occurrence-safe relative name, including any frame/mip suffix but excluding the appended PNG extension.</param>
/// <param name="OutputRoot">The captured destination root, enforced by the existing extraction-path policy.</param>
/// <remarks>No source path, decoder or GUI clock is consulted during publication. The caller retains the pixel allocation through completion.</remarks>
internal sealed record PreparedImageExportRequest(CanvasImage Image, string RelativeName, string OutputRoot);
