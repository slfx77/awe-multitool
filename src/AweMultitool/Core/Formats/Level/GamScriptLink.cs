namespace AweMultitool.Core.Formats.Level;

/// <summary>
///     One scripted connection: a property on one entity naming another entity's tag.
/// </summary>
public sealed record GamScriptLink
{
    public required GamScriptLevel SourceLevel { get; init; }

    public required int SourceIndex { get; init; }

    public required GamObject Source { get; init; }

    /// <summary>The property carrying the reference, e.g. <c>ToggleObject</c>.</summary>
    public required string Property { get; init; }

    /// <summary>The tag as the designer wrote it, case and all.</summary>
    public required string TargetTag { get; init; }

    /// <summary>The level the tag resolved in, or <see langword="null" /> when it resolved nowhere.</summary>
    public GamScriptLevel? TargetLevel { get; init; }

    public int TargetIndex { get; init; } = -1;

    public GamObject? Target { get; init; }

    /// <summary>
    ///     When the reference resolved outside its own level, how many <i>other</i> levels also hold the
    ///     tag — a warning that the pick between them is this catalogue's convention, not the data's.
    /// </summary>
    public int OtherCandidateLevels { get; init; }

    /// <summary>What the tag names: a data row, a code-spawned class, a keyword, or nothing.</summary>
    public GamScriptTargetKind Kind { get; init; } = GamScriptTargetKind.Dangling;

    /// <summary>For <see cref="GamScriptTargetKind.CodeSpawned" />, the C++ class the tag names.</summary>
    public string? CodeSpawnedClass { get; init; }

    public bool IsResolved => Target is not null;

    public bool IsCrossLevel => IsResolved && !ReferenceEquals(TargetLevel, SourceLevel);
}