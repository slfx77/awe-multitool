using System.Numerics;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>The three keyframed curves of one bone in a Granny clip, each with its own times.</summary>
public sealed class GrnBoneCurves
{
    /// <summary>The authored one-based B00 object identity in 1204 header word zero; zero is retained for legacy unmapped inputs.</summary>
    public uint ObjectId { get; init; }

    /// <summary>The original 1204 curve-factory type in header word two; qualified external translation uses type one.</summary>
    public uint CurveType { get; init; }

    public required IReadOnlyList<float> PositionTimes { get; init; }

    /// <summary>The original position-curve degree from track header word three, retained independently of control count.</summary>
    public uint PositionDegree { get; init; }

    public required IReadOnlyList<Vector3> Positions { get; init; }

    public required IReadOnlyList<float> OrientationTimes { get; init; }

    /// <summary>The original quaternion-curve degree from track header word four, without an inferred Slerp policy.</summary>
    public uint OrientationDegree { get; init; }

    public required IReadOnlyList<Quaternion> Orientations { get; init; }

    public required IReadOnlyList<float> ScaleTimes { get; init; }

    public required IReadOnlyList<Vector3> Scales { get; init; }

    /// <summary>The full authored row-major scale/shear controls, without sign or shear loss.</summary>
    public IReadOnlyList<Matrix4x4> ScaleShearMatrices { get; init; } = [];

    /// <summary>
    ///     The scale curve's degree from track header word five. Constant curves and qualified
    ///     degree-zero through degree-two layouts have an executable matrix playback policy.
    /// </summary>
    public uint ScaleShearDegree { get; init; }

    /// <summary>The first local translation, used as this track's bind-pose fingerprint.</summary>
    public Vector3 RestPosition => Positions.Count > 0 ? Positions[0] : Vector3.Zero;

    /// <summary>The clip's last keyframe on this bone, across all three curves.</summary>
    public float LastTime => MathF.Max(Last(PositionTimes), MathF.Max(Last(OrientationTimes), Last(ScaleTimes)));

    private static float Last(IReadOnlyList<float> times)
    {
        return times.Count > 0 ? times[^1] : 0f;
    }
}
