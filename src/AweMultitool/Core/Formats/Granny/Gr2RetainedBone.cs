// SPDX-License-Identifier: 0BSD
using System.Numerics;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>One unchanged source bone and its exact identities in the compatibility rig.</summary>
/// <param name="BoneIndex">The original palette ordinal.</param>
/// <param name="Name">The existing fallback display name.</param>
/// <param name="AuthoredName">The exact authored name, or null when absent.</param>
/// <param name="OriginalParentIndex">The original parent integer, including a possible self-root marker.</param>
/// <param name="ParentIndex">The validated original hierarchy, with roots represented by minus one.</param>
/// <param name="AnimatedNodeIndex">The existing global translation/rotation helper node.</param>
/// <param name="JointNodeIndex">The existing global scale/shear joint node.</param>
/// <param name="BindTransform">Original position and unnormalized quaternion; native scale storage is transposed once.</param>
/// <param name="Components">The actual source component bits, including unknown bits requiring later refusal.</param>
/// <param name="StoredInverse">The untouched authored inverse candidate, before compatibility acceptance or rebuilding.</param>
internal sealed record Gr2RetainedBone(int BoneIndex, string Name, string? AuthoredName, int OriginalParentIndex,
    int ParentIndex, int AnimatedNodeIndex, int JointNodeIndex, SceneGrannySrt BindTransform,
    SceneGranny2TransformComponents Components, Matrix4x4 StoredInverse);

