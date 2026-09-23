using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;

namespace AweMultitool.Core.Presentation.Archives;

/// <summary>Snapshots original cabinet facts into shared details without reading payloads or owning the source.</summary>
internal static class ArchiveDetailsPresentation
{
    /// <summary>Preserves the exact selected record, its authored path and its already assigned export destination.</summary>
    /// <param name="entry">The original cabinet occurrence, including metadata outside the preview or export read limits.</param>
    /// <param name="sourceIdentity">The existing source snapshot marker, independent of names and paths.</param>
    /// <param name="generation">The nonnegative source generation from that snapshot.</param>
    /// <returns>An immutable document with raw paths and deferred localized labels and numeric formatting.</returns>
    /// <exception cref="ArgumentNullException">The occurrence or source identity is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The source generation is negative.</exception>
    /// <remarks>
    /// The document borrows identity markers only. It neither reopens a cabinet nor creates source leases,
    /// changes checked selection, sanitizes authored paths or recalculates export collision policy.
    /// Equal-looking records and later source generations remain separate inspection bindings.
    /// </remarks>
    internal static StructuredDocument Create(CabinetCatalogEntry entry, object sourceIdentity, long generation)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var domain = new InspectionDomain(sourceIdentity, generation, entry,
            typeof(ArchiveDetailsPresentation), typeof(CabinetCatalogEntry), 1);
        DocumentProperty[] facts =
        [
            Fact("Archive.Details.Identity", DocumentText.Raw(entry.Reference.Path)),
            Fact("Archive.Details.Volume", DocumentText.Resource("Archive.Details.Number", entry.Volume)),
            Fact("Archive.Details.Offset", DocumentText.Resource("Archive.Details.Number", entry.Offset)),
            Fact("Fact.Decodedbytes", DocumentText.Resource("Archive.Details.Count", entry.Length)),
            Fact("Fact.Storedbytes", DocumentText.Resource("Archive.Details.Count", entry.StoredLength)),
            Fact("Archive.Details.ExportPath", DocumentText.Raw(entry.ExportPath))
        ];
        return new StructuredDocument(domain, DocumentText.Raw(entry.OriginalPath), new InspectionTarget(domain, 0),
            facts: facts, note: entry.HasConflictingPath ? DocumentText.Resource("Archive.Collision") : null);
    }

    /// <summary>Pairs one catalog label with an immutable raw or deferred display value.</summary>
    /// <param name="key">The invariant application resource key for the fact label.</param>
    /// <param name="value">The preserved source value or explicit numeric-format expression.</param>
    /// <returns>A source-independent property row for the shared native inspector.</returns>
    private static DocumentProperty Fact(string key, DocumentText value) => new(DocumentText.Resource(key), value);
}
