namespace AweMultitool.Core.Formats.Audio;

/// <summary>One addressable sound. Carries no audio — reading is the caller's choice.</summary>
public sealed record AudioRef
{
    public required AudioOrigin Origin { get; init; }

    public required string SourcePath { get; init; }

    public required string Name { get; init; }

    /// <summary>
    ///     Loose only: the source filename relative to the installed-game root, including its original
    ///     extension. Empty for container-backed sounds.
    /// </summary>
    /// <remarks>
    ///     The bare <see cref="Name" /> is not an identity in the later games: dialogue names repeat in
    ///     different scene directories, and flattening them on export would silently overwrite files.
    /// </remarks>
    public string RelativePath { get; init; } = "";

    /// <summary>OMT chunk id, or -1 for a recovered payload the directory does not name.</summary>
    public int ChunkId { get; init; } = -1;

    public int Offset { get; init; }

    public int Length { get; init; }

    /// <summary>Recovered only: these bytes also exist as a live chunk in the same container.</summary>
    public bool IsDuplicateOfLiveChunk { get; init; }

    /// <summary>Recovered only: the payload decodes but holds nothing but silence.</summary>
    public bool IsSilent { get; init; }

    /// <summary>Format and metadata, read at scan time. Null when the payload will not parse.</summary>
    public AudioInfo? Info { get; init; }

    /// <summary>Stable identity for caching a rendered preview.</summary>
    public string Key => $"{SourcePath}|{(int)Origin}|{ChunkId}|{Offset}|{Name}";
}