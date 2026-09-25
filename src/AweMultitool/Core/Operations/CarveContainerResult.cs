using AweMultitool.Core.Formats.Archives;

namespace AweMultitool.Core.Operations;

/// <summary>Contains a borrowed container's filtered findings and unchanged recovery accounting.</summary>
/// <param name="Assets">Candidates after kind and optional uniqueness filtering, in original scan order.</param>
/// <param name="OrphanedBytes">The original sum of free-block and gap extents, retaining overlap behavior.</param>
/// <param name="DuplicateCount">Duplicate candidates excluded after the optional kind filter.</param>
/// <param name="SilentCount">Nonduplicate silent candidates excluded after the optional kind filter.</param>
internal sealed record CarveContainerResult(IReadOnlyList<CarvedAsset> Assets, long OrphanedBytes,
    int DuplicateCount, int SilentCount);
