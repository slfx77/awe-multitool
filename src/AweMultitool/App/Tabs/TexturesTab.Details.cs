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
    private void UpdateDetails(CanvasRef reference, CanvasImage image, BrowserSnapshot snapshot) =>
        DetailsPane.SetDocument(TextureDetailsPresentation.Create(reference, image, snapshot, snapshot.Generation),
            sourceCancellation: snapshot.CancellationToken);
}
