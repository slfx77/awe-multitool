using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Browsing;

/// <summary>Supplies exact archive occurrences to the existing shared browser, preview and export owners.</summary>
public interface IArchiveAssetSource : IAssetSource
{
    /// <summary>The original source path used for refresh, without extracting a replacement folder.</summary>
    string SourcePath { get; }
    /// <summary>The adapter's catalog revision hash; disc sources hash logical entries and input stamps, not raw image bytes.</summary>
    string CatalogFingerprint { get; }
    /// <summary>The archive revision declared by its format reader, or zero when the reader does not expose a revision.</summary>
    int FormatVersion { get; }
    /// <summary>The application-owned archive family; it does not select a shared processing implementation.</summary>
    ArchiveSourceKind Kind { get; }
    /// <summary>Metadata in original record order, preserving duplicate names and identifiers as separate occurrences.</summary>
    IReadOnlyList<ArchiveCatalogEntry> Catalog { get; }
    /// <summary>Resolves only an exact reference emitted by this source's catalog.</summary>
    /// <param name="reference">The original source and occurrence identity, independent of display and export names.</param>
    /// <returns>The immutable source record.</returns>
    /// <exception cref="ArgumentException">The reference is foreign or does not identify an original record.</exception>
    /// <exception cref="NotSupportedException">An unsupported occurrence qualifier was supplied.</exception>
    /// <exception cref="ObjectDisposedException">The source has retired new read admission.</exception>
    ArchiveCatalogEntry GetEntry(AssetReference reference);
}
