using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>One bone's animation: keyframed translation, rotation and scale over shared times.</summary>
/// <remarks>
///     Any of the three channels may be <see langword="null" /> when the bone does not animate it. Each
///     non-null channel runs parallel to <paramref name="Times" />.
/// </remarks>
public sealed record ModelBoneTrack(
    int NodeIndex,
    IReadOnlyList<float> Times,
    IReadOnlyList<Vector3>? Translations,
    IReadOnlyList<Quaternion>? Rotations,
    IReadOnlyList<Vector3>? Scales);