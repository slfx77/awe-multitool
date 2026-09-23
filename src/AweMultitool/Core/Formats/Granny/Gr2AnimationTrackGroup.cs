using System.Numerics;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>A named target skeleton and its transform tracks.</summary>
internal sealed record Gr2AnimationTrackGroup(
    string? Name,
    Matrix4x4 InitialPlacement,
    IReadOnlyList<Gr2TransformTrack> TransformTracks);