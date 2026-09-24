using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Documents;

namespace AweMultitool;

/// <summary>One selectable model.</summary>
public sealed class ModelEntry : ListRow
{
    /// <summary>Gets the exact source path retained for reading, provenance and export.</summary>
    public required string Path { get; init; }

    /// <summary>Gets the existing reader selected for this occurrence.</summary>
    public required ModelSource Source { get; init; }

    /// <summary>Chunk id of the shape, for <see cref="ModelSource.Shape" /> entries.</summary>
    public int ChunkId { get; init; } = -1;

    /// <summary>The original all-entry directory ordinal retained before sorting OMT child labels.</summary>
    public int? OmtDirectoryOrdinal { get; init; }

    /// <summary>
    ///     The character's animations, base mesh first. Each is a separate file that borrows this one's
    ///     surface, so they are listed under the character rather than beside it.
    /// </summary>
    public IReadOnlyList<string> AnimationPaths { get; init; } = [];

    /// <summary>Whether this Granny 1 file contains one usable track per anonymous bone.</summary>
    public bool HasOwnAnimation { get; init; }

    /// <summary>The same-generation Granny clip the user explicitly picked; never populated by discovery.</summary>
    internal string? ExplicitAnimationPath { get; set; }

    /// <summary>The engine class that owns this mesh, when one does.</summary>
    public string? EngineClass { get; init; }

    /// <summary>Verified installation-local actor class and idle registration, separate from source occurrence identity.</summary>
    public GamAnimationBinding? CharacterBinding { get; init; }

    /// <summary>Gets the shared actor label fallback or the original non-character asset label.</summary>
    public DocumentText PresentationLabel => CharacterBinding is { } character
        ? CharacterLabel.Select(nativeId: character.Code)
        : DocumentText.Raw(DisplayName);

    /// <summary>Set for a shape that sits under its container row.</summary>
    public required bool IsChild { get; init; }

    /// <summary>Gets whether the row is displayed beneath its owning source container.</summary>
    public override bool IsChildEntry => IsChild;
}

