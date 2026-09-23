using AweMultitool.Core.Formats.Archives;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Browsing;

/// <summary>Preserves one cabinet record even when its authored path duplicates another record.</summary>
public sealed class CabinetCatalogEntry
{
    /// <summary>Creates metadata for an original file-table position.</summary>
    internal CabinetCatalogEntry(int index, AssetReference reference, ArchiveEntry descriptor,
        string exportPath, bool conflictingPath)
    {
        Index = index;
        Reference = reference;
        Descriptor = descriptor;
        ExportPath = exportPath;
        HasConflictingPath = conflictingPath;
    }

    /// <summary>The zero-based original file-table position.</summary>
    public int Index { get; }
    /// <summary>The unique source and record identity; authored paths are metadata, not keys.</summary>
    public AssetReference Reference { get; }
    /// <summary>The authored path, without sanitization or basename fallback.</summary>
    public string OriginalPath => Descriptor.FullName;
    /// <summary>The decoded byte length declared by the cabinet.</summary>
    public long Length => Descriptor.Size;
    /// <summary>The owning data-volume number.</summary>
    public int Volume => Descriptor.Volume;
    /// <summary>The source record's stored offset.</summary>
    public long Offset => Descriptor.Offset;
    /// <summary>The number of bytes stored in the data volume.</summary>
    public long StoredLength => Descriptor.IsCompressed ? Descriptor.CompressedSize : Descriptor.Size;
    /// <summary>Whether the payload uses the cabinet block decoder.</summary>
    public bool IsCompressed => Descriptor.IsCompressed;
    /// <summary>The safe, stable export path assigned before any selection is made.</summary>
    public string ExportPath { get; }
    /// <summary>Whether path aliases or file/directory conflicts required a unique export name.</summary>
    public bool HasConflictingPath { get; }
    /// <summary>Whether the record fits this adapter's explicit bounded-read policy.</summary>
    public bool CanRead => Length is >= 0 and <= InstallShieldAssetSource.MaximumEntryBytes &&
        StoredLength is >= 0 and <= InstallShieldAssetSource.MaximumEntryBytes && Offset >= 0;
    /// <summary>The immutable native descriptor retained for exact record reads.</summary>
    internal ArchiveEntry Descriptor { get; }
}
