using System.Text.Json.Serialization;

namespace AweMultitool.Core.Formats.Audio;

/// <summary>One addressable sound. Carries no audio — reading is the caller's choice.</summary>
public sealed record AudioRef
{
    public required AudioOrigin Origin { get; init; }

    /// <summary>Identifies loose media candidates without changing the existing serialized audio catalog.</summary>
    /// <remarks>The default preserves WAVE metadata admission for existing loose, live and recovered references.
    /// An encoded candidate is a filename hint, not a claim that a decoder accepts its bytes.</remarks>
    [JsonIgnore]
    public AudioPayloadKind PayloadKind { get; init; }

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

    /// <summary>WAVE metadata read at scan time; null for unreadable WAVE metadata or an unprobed encoded candidate.</summary>
    public AudioInfo? Info { get; init; }

    /// <summary>Stable identity for caching a rendered preview.</summary>
    public string Key => $"{SourcePath}|{(int)Origin}|{ChunkId}|{Offset}|{Name}";
}
