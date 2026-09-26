using System.Collections.Frozen;
using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Core.Operations;

/// <summary>Composes the same source scene and art for previews, GUI exports and CLI rendering.</summary>
internal static class SceneComposition
{
    /// <summary>Reads a scene and composes its captured layer selection without native controls.</summary>
    /// <param name="entry">The original catalog occurrence.</param>
    /// <param name="root">The captured install root for companion art.</param>
    /// <param name="options">The layer and depth choices to freeze before rendering.</param>
    /// <param name="cancellationToken">Cancellation between reading, parsing, art preparation and composition.</param>
    /// <returns>Parsed details, composed pixels and options. The caller owns the returned document's retained source.</returns>
    /// <remarks>Preparation failure closes the document. Successful callers dispose it after their last record reader finishes.</remarks>
    public static SceneRender Compose(SceneEntry entry, string root, SceneCompositorOptions options,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var document = SceneFile.OpenFile(entry.Path, entry.Stem, cancellationToken);
        try
        {
            return Compose(entry, root, document, options, cancellationToken);
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    /// <summary>Composes an already-parsed CLI document through the same art and pixel pipeline as previews.</summary>
    /// <param name="entry">The source occurrence and art-container identity.</param>
    /// <param name="root">The captured install root.</param>
    /// <param name="document">The existing parsed document, including its original diagnostic name.</param>
    /// <param name="options">The layer and depth choices to capture.</param>
    /// <param name="cancellationToken">Cancellation before and after bounded pipeline stages.</param>
    /// <returns>The original document and its complete composed presentation.</returns>
    public static SceneRender Compose(SceneEntry entry, string root, SceneDocument document,
        SceneCompositorOptions options, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = Snapshot(options);
        using var art = SceneArtLibrary.ForScene(entry, root, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var composite = SceneCompositor.Render(document, art, snapshot, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new SceneRender(entry, root, document, composite, art.Missing, art.CanvasCount, snapshot);
    }

    /// <summary>Copies caller-owned layer membership so subsequent UI changes cannot alter admitted work.</summary>
    /// <param name="options">The existing depth, background and occurrence-based layer choices.</param>
    /// <returns>An option value whose membership set cannot be mutated.</returns>
    public static SceneCompositorOptions Snapshot(SceneCompositorOptions options) => options with
    {
        IncludedBodyOffsets = options.IncludedBodyOffsets?.ToFrozenSet()
    };

    /// <summary>Compares actual selected occurrences, retaining the distinction between all and no layers.</summary>
    /// <param name="left">One captured option value.</param>
    /// <param name="right">The requested option value.</param>
    /// <returns>Whether the existing composite represents exactly the requested choices.</returns>
    public static bool SameOptions(SceneCompositorOptions left, SceneCompositorOptions right) =>
        left.DepthOrder == right.DepthOrder && left.IncludeBackground == right.IncludeBackground &&
        (left.IncludedBodyOffsets is null ? right.IncludedBodyOffsets is null :
            right.IncludedBodyOffsets is not null && left.IncludedBodyOffsets.SetEquals(right.IncludedBodyOffsets));
}
