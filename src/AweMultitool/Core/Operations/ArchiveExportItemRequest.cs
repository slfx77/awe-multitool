using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Operations;

/// <summary>Captures one exact browser record and destination without acquiring or replacing a source owner.</summary>
/// <param name="Source">The borrowed folder or archive catalog; the caller retains its source lease through batch completion.</param>
/// <param name="Reference">The original catalog identity whose relative output path is already planned by this source.</param>
/// <param name="OutputRoot">The captured destination; existing files remain protected by the original export operation.</param>
/// <remarks>The batch job token is independent of source replacement and preview cancellation. References and source contents are borrowed, not deep-copied.</remarks>
internal sealed record ArchiveExportItemRequest(AssetBrowserCatalog Source, AssetReference Reference, string OutputRoot)
{
    /// <summary>Captures an original item failure before recovery or cancellation propagation, without retiring its input.</summary>
    /// <remarks>The caller supplies a nonthrowing, thread-safe receiver captured from the admitted action and
    /// keeps it active until this item has drained. Capturing does not transfer or dispose the borrowed source.</remarks>
    public Action<Exception>? CaptureInputFailure { get; init; }

    /// <summary>Preserves archive callers while forwarding to the same source-neutral export operation.</summary>
    /// <param name="source">The original opened archive, borrowed through batch completion.</param>
    /// <param name="reference">The exact archive occurrence.</param>
    /// <param name="outputRoot">The captured destination.</param>
    public ArchiveExportItemRequest(IArchiveAssetSource source, AssetReference reference, string outputRoot)
        : this(AssetBrowserCatalog.FromArchive(source), reference, outputRoot) { }
}
