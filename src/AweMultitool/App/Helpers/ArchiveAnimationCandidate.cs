// SPDX-License-Identifier: 0BSD
using System.Globalization;
using AweMultitool.Core.Browsing;

namespace AweMultitool;

/// <summary>A native search suggestion retaining one original archive animation occurrence.</summary>
internal sealed class ArchiveAnimationCandidate
{
    /// <summary>Captures exact metadata without opening or claiming compatibility for the candidate.</summary>
    /// <param name="entry">The original source record returned by bounded metadata search.</param>
    internal ArchiveAnimationCandidate(ArchiveCatalogEntry entry)
    {
        Entry = entry;
        DisplayName = entry.OriginalPath + " [" + entry.Index.ToString(CultureInfo.InvariantCulture) + "]";
    }

    /// <summary>The original identity, independent of export names or suggestion ordering.</summary>
    internal ArchiveCatalogEntry Entry { get; }

    /// <summary>The authored path and invariant record index used to distinguish duplicate paths.</summary>
    public string DisplayName { get; }
}
