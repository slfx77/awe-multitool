namespace AweMultitool.Core.Formats.Granny;

/// <summary>
///     A Granny 1 animation clip — one <c>0x1204</c> transform track per skeleton bone.
/// </summary>
/// <remarks>
///     The clip carries no duration of its own (the <c>0x120x</c> marker nodes are empty), so it is the
///     largest keyframe time across every track. Tracks are permuted relative to the <c>0506</c>
///     bone array. Each track's object ID joins the source's <c>0C02</c> reference table; sources
///     without that table retain the existing first-transform compatibility assignment.
/// </remarks>
public sealed class GrnClip
{
    public required string Name { get; init; }

    public required IReadOnlyList<GrnBoneCurves> Tracks { get; init; }

    public required float Duration { get; init; }
}
