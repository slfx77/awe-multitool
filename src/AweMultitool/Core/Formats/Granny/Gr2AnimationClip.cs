namespace AweMultitool.Core.Formats.Granny;

/// <summary>One reflected Granny 2 animation and its transform track groups.</summary>
internal sealed record Gr2AnimationClip(
    string Source,
    string? Name,
    float Duration,
    float TimeStep,
    IReadOnlyList<Gr2AnimationTrackGroup> TrackGroups);