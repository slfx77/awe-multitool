// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Owned indexed split-joint preparation without a scene document or source lifetime.</summary>
/// <param name="Nodes">RT parents followed by scale/shear children; indices start at zero.</param>
/// <param name="Skin">Exact joint palette and inverse binds, retaining separate historical export binds when needed.</param>
/// <param name="RootBone">The existing selected root bone index.</param>
/// <param name="Rest">Authored RT values in bone order for clip binding.</param>
internal sealed record GrnSkeletonPreparation(ModelNode[] Nodes, ModelSkin Skin, int RootBone, ModelTrs[] Rest)
{
    private readonly IReadOnlyList<GrnRawBindFrame>? _rawBindFrames;

    /// <summary>Gets an owned immutable snapshot of original 0506 values in bone order, when available.</summary>
    /// <remarks>Independent of the legacy normalized <see cref="Rest"/> values. Record copies share the
    /// immutable snapshot; initializing a replacement snapshots its values again.</remarks>
    internal IReadOnlyList<GrnRawBindFrame>? RawBindFrames
    {
        get => _rawBindFrames;
        init => _rawBindFrames = value is null ? null : Array.AsReadOnly(value.ToArray());
    }
}
