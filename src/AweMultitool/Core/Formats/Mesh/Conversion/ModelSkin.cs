using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>The skeleton a skinned mesh deforms through.</summary>
public sealed class ModelSkin
{
    public required string Name { get; init; }

    /// <summary>The nodes that are joints, in the order the vertices' joint indices address them.</summary>
    public required int[] JointNodeIndices { get; init; }

    /// <summary>Optional authored joint names parallel to the palette, retained separately from generated presentation-node names.</summary>
    /// <remarks>Absent names do not imply anatomy. Consumers must reject ambiguous names before semantic binding.</remarks>
    public IReadOnlyList<string>? JointNames { get; init; }

    /// <summary>The inverse bind matrix for each joint, parallel to <see cref="JointNodeIndices" />.</summary>
    public required Matrix4x4[] InverseBindMatrices { get; init; }

    /// <summary>Optional historical Granny inverse binds paired with projected browser/interchange rest transforms.</summary>
    /// <remarks>Exact native preparation and file export retain the authored hierarchy; unresolved binds explicitly require compatibility export.</remarks>
    public Matrix4x4[]? LegacyExportInverseBindMatrices { get; init; }

    /// <summary>The node the skeleton is rooted at, when one is distinguished.</summary>
    public int? SkeletonRootNodeIndex { get; init; }
}
