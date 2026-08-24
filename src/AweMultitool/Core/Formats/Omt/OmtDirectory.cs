using AweMultitool.Core.Formats.Archives;

namespace AweMultitool.Core.Formats.Omt;

/// <summary>
/// A range of container bytes the directory no longer references, left behind when a chunk was
/// deleted or rewritten at a different length.
/// </summary>
/// <remarks>
/// The editor releases the range without clearing it, so a free block still holds whatever payload
/// last occupied it. That is what makes superseded art and audio recoverable.
/// </remarks>
public readonly record struct OmtFreeBlock(int Offset, int Size)
{
    public int End => Offset + Size;
}

/// <summary>The complete contents of an OMT trailing directory.</summary>
public sealed class OmtDirectory
{
    /// <summary>Live chunks, in directory order.</summary>
    public IReadOnlyList<ArchiveEntry> Entries { get; init; } = [];

    /// <summary>Ranges the directory has released; see <see cref="OmtFreeBlock"/>.</summary>
    public IReadOnlyList<OmtFreeBlock> FreeBlocks { get; init; } = [];

    /// <summary>Absolute offset of the directory itself, as read from the file header.</summary>
    public int DirectoryOffset { get; init; }

    /// <summary>Offset one past the last byte the directory consumed.</summary>
    public int DirectoryEnd { get; init; }
}
