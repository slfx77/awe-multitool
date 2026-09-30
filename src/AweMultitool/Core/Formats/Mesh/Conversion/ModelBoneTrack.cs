using System.Numerics;
using Slfx77.Multitool.Core.Models;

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
    IReadOnlyList<Vector3>? Scales)
{
    /// <summary>Original owned translation controls and source policy, preferred over the retained inspection keys when present.</summary>
    internal SceneGrannyCurve? TranslationCurve { get; init; }
}
