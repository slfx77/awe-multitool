using AweMultitool.Core.Formats.Archives;

namespace AweMultitool.Core.Formats.Omt;

/// <summary>The complete contents of an OMT trailing directory.</summary>
public sealed class OmtDirectory
{
    /// <summary>The original container revision; zero identifies a manually created directory without a parsed header.</summary>
    public int Version { get; init; }

    /// <summary>Whether this directory passed the opt-in strict source boundary and has a complete source census.</summary>
    public bool IsStrictSourceRead { get; init; }

    /// <summary>Original occurrences without name substitution, populated only by strict source reading.</summary>
    public IReadOnlyList<OmtSourceDirectoryEntry> SourceEntries { get; init; } = [];

    /// <summary>Every raw header, type, chunk and free-block record in source order, independent of model filtering.</summary>
    public IReadOnlyList<OmtDirectoryCensusRecord> SourceCensus { get; init; } = [];

    /// <summary>Live chunks, in directory order.</summary>
    public IReadOnlyList<ArchiveEntry> Entries { get; init; } = [];

    /// <summary>Ranges the directory has released; see <see cref="OmtFreeBlock" />.</summary>
    public IReadOnlyList<OmtFreeBlock> FreeBlocks { get; init; } = [];

    /// <summary>Absolute offset of the directory itself, as read from the file header.</summary>
    public int DirectoryOffset { get; init; }

    /// <summary>Offset one past the last byte the directory consumed.</summary>
    public int DirectoryEnd { get; init; }
}
