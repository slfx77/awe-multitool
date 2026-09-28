using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Presentation.Textures;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool;

/// <summary>Adapts the selected image's metadata to the shared native detail presentation.</summary>
public sealed partial class TexturesTab
{
    /// <summary>Publishes copied metadata under the decode's source lifetime without retaining pixel storage in the document.</summary>
    /// <param name="reference">The original selected source occurrence, independent of its display name.</param>
    /// <param name="image">The successfully decoded image also retained by the existing preview/export workflow.</param>
    /// <param name="snapshot">The current source captured before decoding and checked before publication.</param>
    /// <param name="mipLevel">The authored DDS level, absent for formats without an admitted chain.</param>
    /// <param name="mipDiagnostic">A strict-chain inspection failure that does not invalidate the displayed top level.</param>
    /// <param name="frameIndex">The displayed zero-based frame identity, absent for single-frame images.</param>
    /// <param name="frameCount">The inspected total, absent when discovery only admitted a bounded prefix.</param>
    /// <param name="frameDiagnostic">A frame discovery failure that leaves the first-frame preview usable.</param>
    private void UpdateDetails(CanvasRef reference, CanvasImage image, BrowserSnapshot snapshot,
        int? mipLevel = null, string? mipDiagnostic = null, int? frameIndex = null, int? frameCount = null,
        string? frameDiagnostic = null) =>
        DetailsPane.SetDocument(TextureDetailsPresentation.Create(reference, image, snapshot, snapshot.Generation,
                mipLevel, mipDiagnostic, frameIndex, frameCount, frameDiagnostic),
            sourceCancellation: snapshot.CancellationToken);
}
