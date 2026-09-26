using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Assets;
using System.Text.Json.Serialization;

namespace AweMultitool.Core.Browsing;

/// <summary>Preserves an exact archive record independently of duplicate names and safe export paths.</summary>
public sealed class ArchiveCatalogEntry
{
    /// <summary>The common maximum stored or decoded payload size admitted for interactive archive reads.</summary>
    public const long MaximumEntryBytes = 256L * 1024 * 1024;

    /// <summary>Creates metadata for an original file-table position.</summary>
    internal ArchiveCatalogEntry(int index, AssetReference reference, ArchiveEntry descriptor,
        string exportPath, bool conflictingPath, OmtSourceDirectoryEntry? omtEntry = null, long? discSector = null,
        bool isLooseFile = false)
    {
        Index = index;
        Reference = reference;
        Descriptor = descriptor;
        ExportPath = exportPath;
        HasConflictingPath = conflictingPath;
        OmtEntry = omtEntry;
        DiscSector = discSector;
        IsLooseFile = isLooseFile;
    }

    /// <summary>The zero-based original file-table position.</summary>
    public int Index { get; }
    /// <summary>The unique source and record identity; authored paths are metadata, not keys.</summary>
    public AssetReference Reference { get; }
    /// <summary>The authored path, without sanitization or basename fallback.</summary>
    public string OriginalPath => OmtEntry is { } omt ? omt.Type + "/" + omt.Name : Descriptor.FullName;
    /// <summary>The exact OMT type, name, signed chunk ID and directory occurrence, or null for another family.</summary>
    public OmtSourceDirectoryEntry? OmtEntry { get; }
    /// <summary>The starting logical 2048-byte sector for a disc entry, or null for another archive family.</summary>
    public long? DiscSector { get; }
    /// <summary>The decoded byte length declared by the archive.</summary>
    public long Length => Descriptor.Size;
    /// <summary>The owning data-volume number.</summary>
    public int Volume => Descriptor.Volume;
    /// <summary>The native descriptor offset: a logical sector for disc entries, otherwise the stored byte offset.</summary>
    public long Offset => Descriptor.Offset;
    /// <summary>The number of bytes stored in the data volume.</summary>
    public long StoredLength => Descriptor.IsCompressed ? Descriptor.CompressedSize : Descriptor.Size;
    /// <summary>Whether the payload uses the cabinet block decoder.</summary>
    public bool IsCompressed => Descriptor.IsCompressed;
    /// <summary>The safe, stable export path assigned before any selection is made.</summary>
    public string ExportPath { get; }
    /// <summary>Whether path aliases or file/directory conflicts required a unique export name.</summary>
    public bool HasConflictingPath { get; }
    /// <summary>Whether this is a loose file; archive offsets, volumes and compression metadata do not apply.</summary>
    [JsonIgnore]
    public bool IsLooseFile { get; }
    /// <summary>Whether the record has a readable range; loose files stream independently of archive payload limits.</summary>
    public bool CanRead => IsLooseFile ? Length >= 0 : Length is >= 0 and <= MaximumEntryBytes &&
        StoredLength is >= 0 and <= MaximumEntryBytes && Offset >= 0;
    /// <summary>The immutable native descriptor retained for exact record reads.</summary>
    internal ArchiveEntry Descriptor { get; }
}
