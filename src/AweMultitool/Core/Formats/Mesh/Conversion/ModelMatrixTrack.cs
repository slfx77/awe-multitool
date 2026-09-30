using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>An authored local-matrix animation channel targeting one scene node.</summary>
/// <remarks>
///     Matrix channels remain separate from <see cref="ModelBoneTrack.Scales" /> because a full matrix
///     can contain shear that cannot be represented by a TRS scale vector. The times and matrices are
///     parallel and retain the source curve's native keys rather than renderer-specific resampling.
/// </remarks>
/// <param name="NodeIndex">The exact raw-matrix node targeted by this channel.</param>
/// <param name="Times">Finite nondecreasing authored knots, including repeated or negative values.</param>
/// <param name="Matrices">Complete affine controls parallel to the knots.</param>
/// <param name="Interpolation">The source control evaluation convention.</param>
/// <param name="CurveDurationSeconds">The quadratic terminal-knot interval, or zero for the final-knot
/// fallback. Granny 1 supplies its authored knot span; Granny 2 supplies its retained curve duration.
/// Other interpolation policies require zero; this value does not change the clip playback duration.</param>
public sealed record ModelMatrixTrack(
    int NodeIndex,
    IReadOnlyList<float> Times,
    IReadOnlyList<Matrix4x4> Matrices,
    ModelKeyframeInterpolation Interpolation,
    float CurveDurationSeconds = 0);
