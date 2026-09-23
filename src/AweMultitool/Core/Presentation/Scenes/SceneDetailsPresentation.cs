using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;

namespace AweMultitool.Core.Presentation.Scenes;

/// <summary>Copies a composited room's summary into shared details while preserving the map's inspection domain.</summary>
internal static class SceneDetailsPresentation
{
    /// <summary>Snapshots current composition facts, unresolved art names and partial-read notes without owning the source or selecting a layer.</summary>
    /// <param name="render">The retained composition and original scene occurrence.</param>
    /// <param name="domain">The existing map domain, reused through redraws and retired by the caller.</param>
    /// <returns>A localized summary with no fabricated inspection target, including for rooms with no bodies.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="render" /> or <paramref name="domain" /> is null.</exception>
    internal static StructuredDocument Create(SceneRender render, InspectionDomain domain)
    {
        ArgumentNullException.ThrowIfNull(render);
        ArgumentNullException.ThrowIfNull(domain);
        var document = render.Document;
        var composite = render.Composite;
        var facts = new List<DocumentProperty>
        {
            Fact("Fact.Generation", DocumentText.Resource(document.Generation == SceneGeneration.Generation3
                ? "Scenes.Details.Generation3" : "Scenes.Details.Generation2")),
            Fact("Fact.Records", DocumentText.Resource("Scenes.Details.Count", document.Records.Count)),
            Fact("Fact.Room", DocumentText.Resource("Scenes.Details.Dimensions", composite.Image.Width, composite.Image.Height)),
            Fact("Fact.Background", DocumentText.Resource(composite.HasBackground
                ? "Scenes.Details.BackgroundPresent" : "Scenes.Details.BackgroundAbsent")),
            Fact("Fact.Layersdrawn", DocumentText.Resource("Scenes.Details.Count", composite.Drawn))
        };
        if (composite.MissingArt > 0)
            facts.Add(Fact("Fact.Layersmissingart", DocumentText.Resource("Scenes.Details.Count", composite.MissingArt)));
        if (document.Generation == SceneGeneration.Generation2)
            facts.Add(Fact("Fact.Canvasesincontainer", DocumentText.Resource("Scenes.Details.Count", render.CanvasCount)));

        var missing = MissingLines(render.Missing);
        return new StructuredDocument(domain, DocumentText.Raw(render.Entry.Stem),
            caption: DocumentText.Raw(render.Entry.RelativePath), facts: facts,
            note: document.IsComplete ? null : DocumentText.Resource("Scenes.Details.IncompleteNote"),
            sections: missing.Count == 0 ? [] :
                [new DocumentSection(DocumentText.Resource("Gui.ScenesTab.Missingart.Text"), [], lines: missing)]);
    }

    /// <summary>Omits the case-insensitive backdrop probe and retains the first 24 actual missing names plus a localized remainder.</summary>
    /// <param name="missing">Unresolved names in library request order, including any backdrop probe.</param>
    /// <returns>At most 25 immutable display expressions; duplicate authored names remain in their original order.</returns>
    private static List<DocumentText> MissingLines(IReadOnlyList<string> missing)
    {
        const int limit = 24;
        var lines = new List<DocumentText>(Math.Min(missing.Count, limit + 1));
        var count = 0;
        foreach (var name in missing)
        {
            if (string.Equals(name, SceneArtLibrary.BackgroundName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (count++ < limit) lines.Add(DocumentText.Raw(name));
        }
        if (count > limit) lines.Add(DocumentText.Resource("Scenes.Details.MoreMissing", count - limit));
        return lines;
    }

    /// <summary>Pairs an existing fact label with its deferred localized value.</summary>
    /// <param name="key">The label's invariant catalog key.</param>
    /// <param name="value">The copied value expression.</param>
    /// <returns>A UI-independent summary fact.</returns>
    private static DocumentProperty Fact(string key, DocumentText value) => new(DocumentText.Resource(key), value);
}
