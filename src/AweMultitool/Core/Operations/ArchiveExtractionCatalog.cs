using AweMultitool.Core.Formats.Archives;

namespace AweMultitool.Core.Operations;

/// <summary>Describes an opened archive without exposing its payload stream or transferring its lifetime.</summary>
internal sealed class ArchiveExtractionCatalog
{
    /// <summary>Captures source-ordered metadata for a synchronous presentation observer.</summary>
    /// <param name="kind">The detected archive family.</param>
    /// <param name="entries">Parsed records in their original extraction order.</param>
    /// <param name="majorVersion">The InstallShield version, or zero for other archive families.</param>
    internal ArchiveExtractionCatalog(ArchiveExtractionKind kind, IReadOnlyList<ArchiveEntry> entries, int majorVersion = 0)
    {
        ArgumentNullException.ThrowIfNull(entries);
        Kind = kind;
        Entries = Array.AsReadOnly(entries.ToArray());
        MajorVersion = majorVersion;
        GroupCount = kind switch
        {
            ArchiveExtractionKind.Cabinet => entries.Select(static entry => entry.Directory)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            ArchiveExtractionKind.Omt => entries.Select(static entry => entry.Directory)
                .Distinct(StringComparer.Ordinal).Count(),
            _ => 0
        };
    }

    /// <summary>The source family used to select caller-owned presentation.</summary>
    internal ArchiveExtractionKind Kind { get; }
    /// <summary>Source-ordered records; payloads remain unopened until their item executes.</summary>
    internal IReadOnlyList<ArchiveEntry> Entries { get; }
    /// <summary>The source InstallShield major version, or zero when not applicable.</summary>
    internal int MajorVersion { get; }
    /// <summary>The legacy directory or OMT type count, using the format's original comparison rule.</summary>
    internal int GroupCount { get; }
}
