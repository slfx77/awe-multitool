using AweMultitool.Core.Formats.Archives;
using Microsoft.Win32.SafeHandles;

namespace AweMultitool.Core.Operations;

/// <summary>Identifies recovered ranges in the exact file retained by their owning scan result.</summary>
internal sealed class CarveSourceResult
{
    /// <summary>Captures metadata and the original file handle without taking a second independent ownership.</summary>
    /// <param name="sourcePath">The full path used to open the scanned file.</param>
    /// <param name="source">The original stream owned by the scan result until admitted exports finish.</param>
    /// <param name="result">The borrowed scanner's immutable findings and counts.</param>
    internal CarveSourceResult(string sourcePath, FileStream source, CarveContainerResult result)
    {
        SourcePath = sourcePath;
        SourceHandle = source.SafeFileHandle;
        Assets = result.Assets;
        OrphanedBytes = result.OrphanedBytes;
        DuplicateCount = result.DuplicateCount;
        SilentCount = result.SilentCount;
    }

    /// <summary>Gets the captured full source path for labels and output layout, never for reopening recovered ranges.</summary>
    internal string SourcePath { get; }

    /// <summary>Gets findings in original scan order after the requested filters.</summary>
    internal IReadOnlyList<CarvedAsset> Assets { get; }

    /// <summary>Gets the original sum of unreferenced gap and free-block lengths.</summary>
    internal long OrphanedBytes { get; }

    /// <summary>Gets the kind-filtered duplicate count excluded when IncludeAll is false.</summary>
    internal int DuplicateCount { get; }

    /// <summary>Gets the kind-filtered nonduplicate silence count excluded when IncludeAll is false.</summary>
    internal int SilentCount { get; }

    /// <summary>Gets the borrowed exact-file handle for bounded export, valid until the owning scan result is disposed.</summary>
    /// <remarks>An empty source may already have a closed handle because it has no ranges to export. Callers must finish every admitted export before disposing the scan result.</remarks>
    internal SafeFileHandle SourceHandle { get; }
}
