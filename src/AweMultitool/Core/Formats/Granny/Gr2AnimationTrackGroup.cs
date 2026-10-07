using System.Numerics;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>A named target skeleton and its transform tracks.</summary>
internal sealed record Gr2AnimationTrackGroup(
    string? Name,
    Matrix4x4 InitialPlacement,
    IReadOnlyList<Gr2TransformTrack> TransformTracks)
{
    /// <summary>Original signed accumulation flags, retained without masking or inferring a playback mode.</summary>
    internal int AccumulationFlags { get; init; }

    /// <summary>Original root-motion fields; null means unknown, not a known zero displacement or null pointer.</summary>
    internal Gr2RootMotionMetadata? RootMotion { get; init; }

    /// <summary>Original placement values before normalization or flag-based identity substitution.</summary>
    internal SceneGranny2Frame? RawInitialPlacement { get; init; }

    /// <summary>Explicit retained-frame refusal, independent of the existing compatibility matrix.</summary>
    internal string? RawInitialPlacementLimitation { get; init; }
}
