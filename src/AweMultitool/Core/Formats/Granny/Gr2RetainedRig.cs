// SPDX-License-Identifier: 0BSD
using System.Numerics;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Owns original Granny 2 bone identities and channels independently of the compatibility split rig.</summary>
/// <remarks>These values retain source data only. Native scene admission must still qualify placement, inverse binds,
/// duplicate bindings, component bits and the noncycling sampler domain. No Granny 1 mapping is applied.</remarks>
internal sealed class Gr2RetainedRig
{
    /// <summary>Identifies the explicit prepared policies and the offline native evidence that qualified their arithmetic.</summary>
    internal const string PrecisionEvidence = "LCP Granny 2.4.0.10 bf8352a753a7b769faa3fdd4b10ed1b95bf5de2b5432ff5c097a7d87bfb6fb33: " +
        "native receipts qualify PC24 and PC53 independently; this preparation explicitly selects PC53 binding and PC24 rest/sampling. " +
        "These are prepared policies, not declarations in the GR2 file or portable engine defaults.";

    /// <summary>Freezes one model's source hierarchy and exact links to its existing prepared placement and palette.</summary>
    /// <param name="sourceModelIndex">The original model ordinal.</param>
    /// <param name="skeletonName">The exact skeleton name used for track-group binding.</param>
    /// <param name="skinIndex">The existing global prepared skin index.</param>
    /// <param name="placementNodeIndex">The existing global outer model node.</param>
    /// <param name="modelInitialPlacement">The separately interpreted original model placement.</param>
    /// <param name="restPrecision">The explicit arithmetic policy for original rest frames.</param>
    /// <param name="bones">Owned source-order bone records.</param>
    /// <param name="clips">Owned source-order clips and exact matched track records.</param>
    /// <param name="modelInitialFrame">Original model placement components and flags, before compatibility interpretation.</param>
    /// <param name="modelInitialFrameLimitation">Explicit inability to retain a qualified placement frame.</param>
    internal Gr2RetainedRig(int sourceModelIndex, string skeletonName, int skinIndex, int placementNodeIndex,
        Matrix4x4 modelInitialPlacement, SceneGranny2Precision restPrecision,
        IEnumerable<Gr2RetainedBone> bones, IEnumerable<Gr2RetainedClip> clips,
        SceneGranny2Frame? modelInitialFrame = null, string? modelInitialFrameLimitation = null)
    {
        SourceModelIndex = sourceModelIndex;
        SkeletonName = skeletonName;
        SkinIndex = skinIndex;
        PlacementNodeIndex = placementNodeIndex;
        ModelInitialPlacement = modelInitialPlacement;
        RestPrecision = restPrecision;
        ModelInitialFrame = modelInitialFrame;
        ModelInitialFrameLimitation = modelInitialFrameLimitation;
        Bones = Array.AsReadOnly(bones.ToArray());
        Clips = Array.AsReadOnly(clips.ToArray());
    }

    /// <summary>The original model ordinal, independent of generated names.</summary>
    internal int SourceModelIndex { get; }
    /// <summary>The exact skeleton identity used by the existing name binder.</summary>
    internal string SkeletonName { get; }
    /// <summary>The prepared skin whose ordered palette still corresponds to source bone order.</summary>
    internal int SkinIndex { get; }
    /// <summary>The existing outer placement, separate from the source bone hierarchy.</summary>
    internal int PlacementNodeIndex { get; }
    /// <summary>The existing reader's model placement, retained without folding it into bone controls.</summary>
    internal Matrix4x4 ModelInitialPlacement { get; }
    /// <summary>The unchanged source model placement, independent of the compatibility matrix.</summary>
    internal SceneGranny2Frame? ModelInitialFrame { get; }
    /// <summary>An explicit placement retention refusal; null does not infer an absent frame from a matrix.</summary>
    internal string? ModelInitialFrameLimitation { get; }
    /// <summary>The explicit arithmetic policy for constructing and composing retained rest frames.</summary>
    internal SceneGranny2Precision RestPrecision { get; }
    /// <summary>Original complete bone frames and parent indices, without helper-node expansion.</summary>
    internal IReadOnlyList<Gr2RetainedBone> Bones { get; }
    /// <summary>Original clips having an exactly named matching skeleton group, including empty groups.</summary>
    internal IReadOnlyList<Gr2RetainedClip> Clips { get; }
}

