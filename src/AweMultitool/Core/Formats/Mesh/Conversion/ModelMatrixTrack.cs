using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>An authored local-matrix animation channel targeting one scene node.</summary>
/// <remarks>
///     Matrix channels remain separate from <see cref="ModelBoneTrack.Scales" /> because a full matrix
///     can contain shear that cannot be represented by a TRS scale vector. The times and matrices are
///     parallel and retain the source curve's native keys rather than renderer-specific resampling.
/// </remarks>
public sealed record ModelMatrixTrack(
    int NodeIndex,
    IReadOnlyList<float> Times,
    IReadOnlyList<Matrix4x4> Matrices,
    ModelKeyframeInterpolation Interpolation);