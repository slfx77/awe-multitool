// SPDX-License-Identifier: 0BSD
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Composes retained Granny 2 bones and controls without the compatibility rig's split transforms.</summary>
internal static class Gr2NativeSrtRig
{
    /// <summary>Replaces each prepared bone pair with its original complete frame and remaps every dependent identity.</summary>
    /// <param name="parts">Owned source records and the existing geometry, placement and palette order.</param>
    /// <param name="cancellationToken">Cancellation at each bone, node, skin and track boundary.</param>
    /// <returns>Native hierarchy, palettes, original clips and scenes, retaining mesh and skin indices.</returns>
    /// <exception cref="NotSupportedException">A retained rig, binding, placement or source curve cannot be represented faithfully.</exception>
    /// <exception cref="OperationCanceledException">Preparation is canceled before publication.</exception>
    /// <remarks>Outer presentation nodes are independent of the original skeleton. This adapter does not qualify
    /// native vertex-deformer rounding or invent root-motion correction. Work and storage are O(N + B + T),
    /// apart from sorting C clip ordinals in O(C log C) and copying their immutable metadata.</remarks>
    internal static (IReadOnlyList<SceneNode> Nodes, IReadOnlyList<SceneSkin> Skins,
        IReadOnlyList<SceneAnimation> Animations, IReadOnlyList<SceneDefinition> Scenes) Prepare(
        Gr2PreparedModel parts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parts);
        cancellationToken.ThrowIfCancellationRequested();
        var representatives = Enumerable.Range(0, parts.Nodes.Count).ToArray();
        var bones = new Dictionary<int, (Gr2RetainedRig Rig, Gr2RetainedBone Bone)>();
        var rigs = new Dictionary<int, Gr2RetainedRig>();
        var occupied = new HashSet<int>();
        var rigidBinds = new Dictionary<int, SceneRigidSkinBinding>();
        foreach (var rig in parts.RetainedRigs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (rig.ModelInitialFrameLimitation is { } placementLimitation)
                throw new NotSupportedException(placementLimitation);
            if (rig.ModelInitialFrame is null || (uint)rig.PlacementNodeIndex >= (uint)parts.Nodes.Count)
                throw new NotSupportedException("Granny 2 native preparation requires the original model placement frame.");
            if ((uint)rig.SkinIndex >= (uint)parts.Skins.Count || !rigs.TryAdd(rig.SkinIndex, rig) ||
                rig.Bones.Count != parts.Skins[rig.SkinIndex].JointNodeIndices.Length)
                throw new NotSupportedException("Granny 2 retained rigs must identify distinct complete palettes.");
            for (var index = 0; index < rig.Bones.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var bone = rig.Bones[index];
                if (bone.BoneIndex != index || bone.ParentIndex < -1 || bone.ParentIndex >= rig.Bones.Count ||
                    (uint)bone.AnimatedNodeIndex >= (uint)parts.Nodes.Count ||
                    (uint)bone.JointNodeIndex >= (uint)parts.Nodes.Count ||
                    !occupied.Add(bone.AnimatedNodeIndex) || !occupied.Add(bone.JointNodeIndex) ||
                    parts.Skins[rig.SkinIndex].JointNodeIndices[index] != bone.JointNodeIndex ||
                    !SceneAffineTransform.IsFiniteAffine(bone.StoredInverse))
                    throw new NotSupportedException("Granny 2 retained bone identity or authored inverse is invalid.");
                var animated = parts.Nodes[bone.AnimatedNodeIndex];
                var joint = parts.Nodes[bone.JointNodeIndex];
                if (animated.MeshIndex is not null || joint.MeshIndex is not null ||
                    animated.SkinIndex is not null || joint.SkinIndex is not null ||
                    animated.ChildNodeIndices.Count != 1 || animated.ChildNodeIndices[0] != bone.JointNodeIndex)
                    throw new NotSupportedException("Granny 2 bone collapse requires the original prepared transform pair.");
                representatives[bone.JointNodeIndex] = bone.AnimatedNodeIndex;
                bones.Add(bone.AnimatedNodeIndex, (rig, bone));
                foreach (var child in joint.ChildNodeIndices)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if ((uint)child >= (uint)parts.Nodes.Count)
                        throw new NotSupportedException("Granny 2 joint child is outside the retained hierarchy.");
                    if (parts.Nodes[child].MeshIndex is not null && parts.Nodes[child].SkinIndex is null &&
                        !rigidBinds.TryAdd(child, new SceneRigidSkinBinding(rig.SkinIndex, bone.BoneIndex)))
                        throw new NotSupportedException("Granny 2 rigid attachment has more than one source bone.");
                }
            }
        }
        if (rigs.Count != parts.Skins.Count)
            throw new NotSupportedException("Granny 2 native skinning requires original records for every prepared palette.");
        var remap = new int[representatives.Length];
        var count = 0;
        for (var index = 0; index < remap.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (representatives[index] == index) remap[index] = count++;
        }
        for (var index = 0; index < remap.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            remap[index] = remap[representatives[index]];
        }
        var nodes = new List<SceneNode>(count);
        for (var index = 0; index < parts.Nodes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (representatives[index] != index) continue;
            var original = parts.Nodes[index];
            if (bones.TryGetValue(index, out var retained))
            {
                var bone = retained.Bone;
                var frame = new SceneGranny2Frame(bone.BindTransform, bone.Components, retained.Rig.RestPrecision);
                var children = Remap(parts.Nodes[bone.JointNodeIndex].ChildNodeIndices, remap, cancellationToken);
                nodes.Add(new SceneNode(original.Name, frame, children, extrasJson: SceneJson.Serialize(new JsonObject
                {
                    ["aweGr2Bone"] = new JsonObject
                    {
                        ["model"] = retained.Rig.SourceModelIndex,
                        ["bone"] = bone.BoneIndex,
                        ["sourceParent"] = bone.OriginalParentIndex,
                        ["preparedAnimated"] = index,
                        ["preparedJoint"] = bone.JointNodeIndex
                    }
                })));
            }
            else
            {
                var prepared = ModelRigPreparation.Node(original, true);
                var children = Remap(original.ChildNodeIndices, remap, cancellationToken);
                nodes.Add(CopyNode(prepared, children, rigidBinds.GetValueOrDefault(index)));
            }
        }
        var skins = new List<SceneSkin>(parts.Skins.Count);
        for (var index = 0; index < parts.Skins.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var original = ModelRigPreparation.Skin(parts.Skins[index], cancellationToken);
            var rig = rigs[index];
            skins.Add(new SceneSkin(original.Name, Remap(original.JointNodeIndices, remap, cancellationToken),
                rig.Bones.Select(static bone => bone.StoredInverse),
                original.SkeletonRootNodeIndex is { } root ? remap[root] : null, original.ExtrasJson));
        }
        var animations = Animations(parts.RetainedRigs, remap, cancellationToken);
        var scenes = new List<SceneDefinition>(parts.Scenes.Count);
        foreach (var scene in parts.Scenes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            scenes.Add(new SceneDefinition(scene.Name, Remap(scene.RootNodeIndices, remap, cancellationToken)));
        }
        cancellationToken.ThrowIfCancellationRequested();
        return (nodes, skins, animations, scenes);
    }

    /// <summary>Copies presentation nodes and binds rigid attachments to the original exact palette ordinal.</summary>
    /// <param name="source">The independent prepared node.</param>
    /// <param name="children">The complete remapped child sequence.</param>
    /// <param name="rigidBinding">The source palette selection, or null to retain an ordinary presentation matrix.</param>
    /// <returns>A node with the exact original binding; the authored inverse remains owned by its skin.</returns>
    private static SceneNode CopyNode(SceneNode source, IReadOnlyList<int> children, SceneRigidSkinBinding? rigidBinding) =>
        new(source.Name, rigidBinding is null ? source.LocalTransform : Matrix4x4.Identity,
            children, source.MeshIndex, source.ExtrasJson, source.SkinIndex,
            source.Presentation, source.MorphWeights, source.CameraIndex)
        {
            Visible = source.Visible,
            RestPoseProvenance = source.RestPoseProvenance,
            Role = source.Role,
            Billboard = source.Billboard,
            WorldComposition = source.WorldComposition,
            RigidSkinBinding = rigidBinding
        };

    /// <summary>Copies ordered graph identities through the complete old-to-new map without deduplicating malformed edges.</summary>
    /// <param name="source">Existing node references.</param>
    /// <param name="remap">One valid replacement for every prepared node.</param>
    /// <param name="token">Cancellation while copying references.</param>
    /// <returns>Owned remapped identities in their original order.</returns>
    /// <exception cref="NotSupportedException">A reference is outside the prepared node domain.</exception>
    private static int[] Remap(IReadOnlyList<int> source, int[] remap, CancellationToken token)
    {
        var result = new int[source.Count];
        for (var index = 0; index < result.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            if ((uint)source[index] >= (uint)remap.Length)
                throw new NotSupportedException("Granny 2 retained graph reference is outside the prepared node domain.");
            result[index] = remap[source[index]];
        }
        return result;
    }

    /// <summary>Joins model instances by original clip ordinal while retaining each exact bone binding.</summary>
    /// <param name="rigs">Original per-model rigs and selected clips.</param>
    /// <param name="remap">Complete prepared-node identity mapping.</param>
    /// <param name="token">Cancellation before each group, clip and track.</param>
    /// <returns>Clips ordered by original ordinal; repeated names are independent identities.</returns>
    /// <exception cref="NotSupportedException">A clip has inconsistent identity, conflicting bindings or unqualified source semantics.</exception>
    [SuppressMessage("Major Code Smell", "S1244:Floating point numbers should not be tested for equality",
        Justification = "Clip duration and time step are exact retained source identity fields; a tolerance would admit different source clips.")]
    private static List<SceneAnimation> Animations(IReadOnlyList<Gr2RetainedRig> rigs,
        int[] remap, CancellationToken token)
    {
        var result = new List<SceneAnimation>();
        var groups = rigs.SelectMany(rig => rig.Clips.Select(clip => (Rig: rig, Clip: clip)))
            .GroupBy(static entry => entry.Clip.SourceClipIndex).OrderBy(static group => group.Key);
        foreach (var group in groups)
        {
            token.ThrowIfCancellationRequested();
            var first = group.First().Clip;
            var tracks = new List<SceneMatrixTrack>();
            var bindings = new HashSet<int>();
            foreach (var (rig, clip) in group)
            {
                token.ThrowIfCancellationRequested();
                if (!StringComparer.Ordinal.Equals(clip.Source, first.Source) ||
                    !StringComparer.Ordinal.Equals(clip.Name, first.Name) || !clip.Duration.Equals(first.Duration) ||
                    !clip.TimeStep.Equals(first.TimeStep) || !float.IsFinite(clip.Duration) || clip.Duration < 0)
                    throw new NotSupportedException("Granny 2 instances disagree on the original clip identity or timing.");
                var sourceGroups = AdmitGroups(clip, token);
                foreach (var track in clip.Tracks)
                {
                    token.ThrowIfCancellationRequested();
                    if (!sourceGroups.Contains(track.SourceGroupIndex))
                        throw new NotSupportedException("Granny 2 track lacks its original group controller policy.");
                    if (track.Limitation is { } limitation) throw new NotSupportedException(limitation);
                    if (track.GroupInitialFrameLimitation is { } groupLimitation)
                        throw new NotSupportedException(groupLimitation);
                    if (track.Curve is null || (uint)track.BoneIndex >= (uint)rig.Bones.Count)
                        throw new NotSupportedException("Granny 2 track lacks its original curve or exact bone identity.");
                    if (track.GroupInitialFrame is null)
                        throw new NotSupportedException("Granny 2 native preparation requires the original group placement frame.");
                    // The qualified LCP controlled-sampling path binds by name without group/model placement rebasing.
                    // Actor-root presentation and root-motion extraction are independent of the sampled local frame.
                    if (track.Curve.BindFrame != rig.Bones[track.BoneIndex].BindTransform)
                        throw new NotSupportedException("Granny 2 source binding must use the retained target bone frame.");
                    ValidateDomain(track.Curve, clip.Duration);
                    var node = remap[rig.Bones[track.BoneIndex].AnimatedNodeIndex];
                    if (!bindings.Add(node))
                        throw new NotSupportedException("Granny 2 clip contains multiple source tracks for one bone.");
                    tracks.Add(new SceneMatrixTrack(node, track.Curve));
                }
            }
            var clock = tracks.Count == 0
                ? new SceneAnimationClock(1, 0, 0, first.Duration, SceneAnimationCycle.Clamp) : null;
            var metadata = new JsonObject
            {
                ["aweGr2SourceClip"] = group.Key,
                ["source"] = first.Source,
                ["timeStep"] = first.TimeStep,
                ["sampling"] = "single-unit-noncycling"
            };
            if (group.Any(static entry => entry.Clip.Groups.Any(static source => source.AccumulationFlags is 1 or 3)))
                metadata["aweGr2ControllerPolicy"] = "granny-2.4.0.10-mode1-zero-loop-fixed-placement";
            result.Add(new SceneAnimation(first.Name ?? $"animation_{group.Key}", [],
                extrasJson: SceneJson.Serialize(metadata),
                matrixTracks: tracks, durationSeconds: first.Duration, clock: clock));
        }
        return result;
    }

    /// <summary>Admits mode zero and mode one with known zero root displacement under the prepared controller policy.</summary>
    /// <param name="clip">Original matched groups, including groups with no bound track.</param>
    /// <param name="token">Cancellation while checking each source group.</param>
    /// <returns>The exact original group ordinals admitted for this clip.</returns>
    /// <exception cref="NotSupportedException">Group identity is ambiguous or requires unqualified root-motion behavior.</exception>
    private static HashSet<int> AdmitGroups(Gr2RetainedClip clip, CancellationToken token)
    {
        var groups = new HashSet<int>();
        foreach (var group in clip.Groups)
        {
            token.ThrowIfCancellationRequested();
            if (group.SourceGroupIndex < 0 || !groups.Add(group.SourceGroupIndex))
                throw new NotSupportedException("Granny 2 source group controller identity is invalid or duplicated.");
            // In the qualified 2.4.0.10 default controller, masks 0x1 and 0x4 select separate accumulation modes.
            // Mode one keeps local T/Q/S, and a known positive-zero loop has no displacement in the
            // existing unit-weight, finite, noncycling interval. Outer placement remains independent.
            if (group.AccumulationFlags is not (0 or 2) && !HasZeroRootMotion(group, clip.Duration))
                throw new NotSupportedException($"Granny 2 group {group.SourceGroupIndex} accumulation flags " +
                    $"0x{unchecked((uint)group.AccumulationFlags):X8} require qualified root-motion handling.");
        }
        return groups;
    }

    /// <summary>Recognizes mode one's zero contribution from original fields or a qualified SDK conversion.</summary>
    /// <param name="group">Original flags and owned source motion fields; null metadata remains unqualified.</param>
    /// <param name="duration">The original finite positive interval used by the unit, noncycling sampler.</param>
    /// <returns>Whether the declared 2.4.0.10 controller leaves the independent outer placement fixed.</returns>
    /// <remarks>This is the prepared SDK policy, not an assertion about a game's controller choices or repeated
    /// UpdateModelMatrix calls. Periodic motion, negative zero, unknown flags and nonzero loops remain unsupported.</remarks>
    private static bool HasZeroRootMotion(Gr2RetainedGroup group, float duration) =>
        group.AccumulationFlags is 1 or 3 && float.IsFinite(duration) && duration > 0 &&
        group.RootMotion is { PeriodicLoop: null, RootMotion: null } motion &&
        (motion.HasRootMotionMember || motion.Conversion == Gr2RootMotionConversion.Granny24010Legacy124Null) &&
        BitConverter.SingleToInt32Bits(motion.LoopTranslation.X) == 0 &&
        BitConverter.SingleToInt32Bits(motion.LoopTranslation.Y) == 0 &&
        BitConverter.SingleToInt32Bits(motion.LoopTranslation.Z) == 0;

    /// <summary>Admits the entire advertised playback interval only when every varying original curve covers it.</summary>
    /// <param name="source">The already bounded raw track.</param>
    /// <param name="duration">The finite original clip duration.</param>
    /// <exception cref="NotSupportedException">Playback would require extrapolation or unqualified cyclic source windows.</exception>
    private static void ValidateDomain(SceneGranny2SrtCurve source, float duration)
    {
        IEnumerable<SceneGrannyCurve?> curves = [source.Translation, source.Rotation];
        curves = curves.Concat(source.ScaleRows);
        foreach (var curve in curves)
        {
            if (curve is not null && curve.Times.Count > 1 && (curve.Times[0] > 0 || curve.Times[^1] < duration))
                throw new NotSupportedException("Granny 2 playback requires every varying source curve to cover the complete noncycling clip.");
        }
    }
}
