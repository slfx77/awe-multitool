using AweMultitool.Core.Formats.Gen4;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;

namespace AweMultitool.Core.Presentation.Scenes;

/// <summary>Snapshots generation-four level and walk-grid summaries without importing application entries or controlling map selection.</summary>
internal static class Gen4DetailsPresentation
{
    /// <summary>Preserves parsed integrity, collision groups, bounds and authored-marker caveats in the existing map domain.</summary>
    /// <param name="document">The original parsed level, including all object properties.</param>
    /// <param name="grid">The displayed grid measurements and optional visible object markers.</param>
    /// <param name="title">The invariant source entry display name.</param>
    /// <param name="relativePath">The invariant path within the active source.</param>
    /// <param name="domain">The exact map inspection domain retained across marker redraws.</param>
    /// <returns>An immutable summary with a null target; no arbitrary cell or object is selected.</returns>
    /// <exception cref="ArgumentNullException">The document, grid, title, relative path or inspection domain is null.</exception>
    internal static StructuredDocument Create(LevelDocument document, Gen4WalkGridRender grid,
        string title, string relativePath, InspectionDomain domain)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(relativePath);
        ArgumentNullException.ThrowIfNull(domain);
        var facts = new List<DocumentProperty>
        {
            Fact("Fact.Generation", DocumentText.Resource("Gen4.Details.Generation")),
            Fact("Fact.Objects", DocumentText.Resource("Gen4.Details.Count", document.Objects.Count)),
            Fact("Fact.Properties", DocumentText.Resource("Gen4.Details.Count", document.Objects.Sum(entity => (long)entity.Properties.Count))),
            Fact("Fact.File", document.IsComplete ? DocumentText.Resource("Gen4.Details.Complete")
                : DocumentText.Resource("Gen4.Details.Partial", document.BytesConsumed, document.Length)),
            Fact("Fact.Grid", DocumentText.Resource("Gen4.Details.Dimensions", LevelDocument.WalkGridSide, LevelDocument.WalkGridSide)),
            Fact("Fact.Marked", DocumentText.Resource("Gen4.Details.Count", grid.MarkedCells))
        };
        if (grid.ObjectMarkers.Count > 0)
            facts.Add(Fact("Fact.3Dobjectmarkers", DocumentText.Resource("Gen4.Details.Count", grid.ObjectMarkers.Count)));
        for (var value = 1; value <= 4; value++)
            facts.Add(new DocumentProperty(DocumentText.Resource("Gen4.Details.Group", value),
                DocumentText.Resource("Gen4.Details.Count", grid.CellCounts[value])));
        if (grid.UnknownCells > 0)
            facts.Add(Fact("Fact.Unknownvalues", DocumentText.Resource("Gen4.Details.Count", grid.UnknownCells)));
        if (grid.MarkedBounds is { } bounds)
            facts.Add(Fact("Fact.Markedbounds", DocumentText.Resource("Gen4.Details.Bounds",
                bounds.X, bounds.Y, bounds.Right, bounds.Bottom, bounds.Width, bounds.Height)));

        var marked = grid.MarkedBounds is not null;
        var note = DocumentText.Resource(marked ? "Gen4.Details.MarkedNote" : "Gen4.Details.EmptyNote");
        if (grid.ObjectMarkers.Count > 0)
            note = DocumentText.Resource("Gen4.Details.CombinedNotes", note,
                DocumentText.Resource(marked ? "Gen4.Details.MarkedMarkersNote" : "Gen4.Details.EmptyMarkersNote"));
        return new StructuredDocument(domain, DocumentText.Raw(title), caption: DocumentText.Raw(relativePath), facts: facts, note: note);
    }

    /// <summary>Pairs an existing catalog fact label with its deferred value.</summary>
    /// <param name="key">The invariant resource key for the label.</param>
    /// <param name="value">The copied numeric or explanatory expression.</param>
    /// <returns>A fact independent of controls and source ownership.</returns>
    private static DocumentProperty Fact(string key, DocumentText value) => new(DocumentText.Resource(key), value);
}
