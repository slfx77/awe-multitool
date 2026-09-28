using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;

namespace AweMultitool.Core.Presentation.Textures;

/// <summary>Snapshots decoded texture and source-format facts into shared details without owning pixels or source readers.</summary>
internal static class TextureDetailsPresentation
{
    /// <summary>Retains the selected occurrence's provenance, decoded dimensions and applicable stored-format metadata.</summary>
    /// <param name="reference">The exact source occurrence whose optional header facts were discovered by the adapter.</param>
    /// <param name="image">The decoded image actually shown in the preview.</param>
    /// <param name="sourceIdentity">The caller's existing source snapshot marker.</param>
    /// <param name="generation">The nonnegative source generation, independent of filenames and chunk IDs.</param>
    /// <param name="mipLevel">Optional authored DDS level represented by the displayed pixels.</param>
    /// <param name="mipDiagnostic">An optional strict-chain rejection, independent of a successful top-level decode.</param>
    /// <param name="frameIndex">The displayed zero-based source frame, absent for single-frame images.</param>
    /// <param name="frameCount">The inspected total, absent when discovery only admitted a bounded prefix.</param>
    /// <param name="frameDiagnostic">A bounded discovery rejection that preserves the first-frame preview.</param>
    /// <returns>An immutable, live-localizable document that borrows identity markers without retaining decoded pixels.</returns>
    /// <remarks>Absent header or OMT fields remain absent. Palette kind exactly <c>none</c> is omitted, as is a
    /// nonpositive stored size. Separate equal-looking occurrences always receive separate inspection bindings.</remarks>
    internal static StructuredDocument Create(CanvasRef reference, CanvasImage image, object sourceIdentity, long generation,
        int? mipLevel = null, string? mipDiagnostic = null, int? frameIndex = null, int? frameCount = null,
        string? frameDiagnostic = null)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(image);
        var domain = new InspectionDomain(sourceIdentity, generation, reference,
            typeof(TextureDetailsPresentation), typeof(CanvasRef), 1);
        var origin = reference.Origin switch
        {
            CanvasOrigin.Recovered => "Textures.Details.OriginRecovered",
            CanvasOrigin.LooseFile => "Textures.Details.OriginLoose",
            _ => "Textures.Details.OriginLive"
        };
        var facts = new List<DocumentProperty>
        {
            Fact("Fact.Source", DocumentText.Resource(origin)),
            Fact(reference.Origin == CanvasOrigin.LooseFile ? "Fact.File" : "Textures.Details.Container",
                DocumentText.Raw(Path.GetFileName(reference.SourcePath)))
        };
        if (reference.ChunkId >= 0)
            facts.Add(Fact("Fact.Chunkid", DocumentText.Resource("Textures.Details.Number", reference.ChunkId)));
        facts.Add(Fact("Fact.Dimensions", DocumentText.Resource("Textures.Details.Dimensions", image.Width, image.Height)));
        if (mipLevel is { } level)
            facts.Add(Fact("Textures.Details.MipLevel", DocumentText.Resource("Textures.Details.Number", level)));
        if (frameIndex is { } frame)
            facts.Add(Fact("Textures.Details.Frame", frameCount is { } count
                ? DocumentText.Resource("Textures.Details.FramePosition", frame + 1, count)
                : DocumentText.Resource("Textures.Details.Number", frame + 1)));
        if (reference.Info is { } info) AddFormatFacts(facts, info);
        if (reference.Length > 0)
            facts.Add(Fact("Fact.Storedbytes", DocumentText.Resource("Textures.Details.Count", reference.Length)));
        facts.Add(Fact("Fact.Decodedbytes", DocumentText.Resource("Textures.Details.Count", image.Rgba.Length)));

        var note = reference.Origin == CanvasOrigin.Recovered ? DocumentText.Resource("Textures.Details.RecoveredNote") : null;
        if (mipDiagnostic is not null)
            note = DocumentText.Resource("Textures.Details.MipUnavailable", DocumentText.Raw(mipDiagnostic));
        else if (frameDiagnostic is not null)
            note = DocumentText.Resource("Textures.Details.FramesUnavailable", DocumentText.Raw(frameDiagnostic));
        return new StructuredDocument(domain, DocumentText.Raw(reference.Name), new InspectionTarget(domain, 0), facts: facts,
            note: note);
    }

    /// <summary>Copies declared depth/transparency and only those storage fields actually supplied by an OMT header.</summary>
    /// <param name="facts">The new document's ordered fact collection.</param>
    /// <param name="info">The original parsed metadata, independent of decoded pixel measurements.</param>
    private static void AddFormatFacts(List<DocumentProperty> facts, CanvasInfo info)
    {
        facts.Add(Fact("Fact.Depth", DocumentText.Resource("Textures.Details.Depth", info.Depth)));
        facts.Add(Fact("Fact.Transparency", DocumentText.Resource(info.Transparency switch
        {
            TransparencyKind.ColorKey => "Textures.Details.TransparencyKeyed",
            TransparencyKind.AlphaChannel => "Textures.Details.TransparencyAlpha",
            _ => "Textures.Details.TransparencyNone"
        })));
        if (info.Omt is not { } omt) return;

        facts.Add(Fact("Fact.Packunit", DocumentText.Resource("Textures.Details.PackUnit", omt.PackUnitSize)));
        facts.Add(Fact("Fact.Rowbytes", DocumentText.Resource("Textures.Details.Count", omt.RowBytes)));
        if (omt.PaletteKind != "none")
            facts.Add(Fact("Fact.Palette", DocumentText.Resource("Textures.Details.Palette",
                DocumentText.Raw(omt.PaletteKind), omt.PaletteEntries)));
    }

    /// <summary>Pairs an existing fact label with explicitly raw or deferred localized content.</summary>
    /// <param name="key">The invariant catalog label key.</param>
    /// <param name="value">The immutable fact value.</param>
    /// <returns>A source-independent native property row.</returns>
    private static DocumentProperty Fact(string key, DocumentText value) => new(DocumentText.Resource(key), value);
}
