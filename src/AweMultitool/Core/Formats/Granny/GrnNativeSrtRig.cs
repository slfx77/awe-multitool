// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Builds the native external-animation rig from owned raw binds without changing the legacy split rig.</summary>
internal static class GrnNativeSrtRig
{
    /// <summary>Retains bone and palette indices while placing complete native local matrices on the existing skin joints.</summary>
    /// <param name="parts">Owned model preparation with successfully retained external SRT sources.</param>
    /// <param name="cancellationToken">Cancels each bone, hierarchy visit and source-track publication.</param>
    /// <returns>Native nodes, the same ordered palette with derived inverse binds, and the selected source clip.</returns>
    /// <exception cref="NotSupportedException">The complete raw rig is unavailable, malformed, cyclic or singular.</exception>
    /// <exception cref="ArithmeticException">A qualified local or parent composition cannot retain finite values.</exception>
    /// <exception cref="OperationCanceledException">Preparation is canceled before publication.</exception>
    /// <remarks>Source-space binds use the qualified Granny arithmetic; inverse binds use Shared's affine inverse.
    /// This does not establish native inverse/skinning arithmetic or presentation-basis rounding equivalence.
    /// Work and auxiliary storage are O(B + T), for retained bones and mapped tracks.</remarks>
    internal static (List<SceneNode> Nodes, SceneSkin Skin, List<SceneAnimation> Animations) Prepare(
        GrnPreparedModel parts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parts);
        cancellationToken.ThrowIfCancellationRequested();
        if (parts.Animation.SrtLimitations.Count != 0)
            throw new NotSupportedException(string.Join("; ", parts.Animation.SrtLimitations));
        var skeleton = parts.Skeleton;
        var binds = skeleton.RawBindFrames;
        var sources = parts.Animation.SrtSources;
        var boneCount = skeleton.Rest.Length;
        if (binds is null || sources is null || binds.Count != boneCount || sources.Count != boneCount ||
            skeleton.Nodes.Length != checked(boneCount * 2) || skeleton.Skin.JointNodeIndices.Length != boneCount)
            throw new NotSupportedException("Granny 1 native SRT requires complete raw binds, source slots and split-node identities.");
        var locals = new Matrix4x4[boneCount];
        var parents = new int[boneCount];
        for (var bone = 0; bone < boneCount; bone++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (skeleton.Skin.JointNodeIndices[bone] != boneCount + bone)
                throw new NotSupportedException("Granny 1 native SRT requires the retained split-joint palette order.");
            var raw = binds[bone];
            if (raw.ParentIndex != uint.MaxValue && raw.ParentIndex >= boneCount)
                throw new NotSupportedException($"Granny 1 bone {bone} has an invalid native parent index.");
            parents[bone] = raw.ParentIndex == uint.MaxValue || raw.ParentIndex == bone ? -1 : (int)raw.ParentIndex;
            locals[bone] = SceneGrannySrtMath.ToLocalMatrix(new SceneGrannySrt(raw.Position, raw.Orientation,
                Matrix4x4.Transpose(raw.ScaleShear)));
        }
        var worlds = ComposeRest(locals, parents, cancellationToken);
        var inverseBinds = new Matrix4x4[boneCount];
        var nodes = new List<SceneNode>(skeleton.Nodes.Length);
        for (var node = 0; node < skeleton.Nodes.Length; node++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var original = skeleton.Nodes[node];
            nodes.Add(new SceneNode(original.Name, node < boneCount ? Matrix4x4.Identity : locals[node - boneCount],
                original.ChildNodeIndices)
            {
                WorldComposition = SceneWorldComposition.Granny1Pc53
            });
        }
        var tracks = new List<SceneMatrixTrack>(boneCount);
        var rootCount = 0;
        for (var bone = 0; bone < boneCount; bone++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!SceneAffineTransform.TryInvert(worlds[bone], out inverseBinds[bone]))
                throw new NotSupportedException($"Granny 1 bone {bone} has a singular native bind; an identity inverse would change skinning.");
            if (parents[bone] < 0) rootCount++;
            if (sources[bone] is { } source)
                tracks.Add(new SceneMatrixTrack(skeleton.Skin.JointNodeIndices[bone], source));
        }
        var originalSkin = ModelRigPreparation.Skin(skeleton.Skin, cancellationToken);
        var skin = new SceneSkin(originalSkin.Name, originalSkin.JointNodeIndices, inverseBinds,
            rootCount == 1 ? originalSkin.SkeletonRootNodeIndex : null, originalSkin.ExtrasJson);
        var name = parts.Animation.SrtClipName
            ?? throw new NotSupportedException("Granny 1 native SRT preparation lost the selected clip identity.");
        var duration = parts.Animation.SrtClipDurationSeconds
            ?? throw new NotSupportedException("Granny 1 native SRT preparation lost the selected clip duration.");
        // A mapped clip may contain only absent channels. Retain its transport interval without inventing motion.
        var heldClock = tracks.Count == 0 ? new SceneAnimationClock(1, 0, 0, duration, SceneAnimationCycle.Clamp) : null;
        var animations = new List<SceneAnimation>
        {
            new(name, [], matrixTracks: tracks, durationSeconds: duration, clock: heldClock)
        };
        cancellationToken.ThrowIfCancellationRequested();
        return (nodes, skin, animations);
    }

    /// <summary>Finds every source root before mesh and presentation nodes are appended.</summary>
    /// <param name="nodes">The complete owned native skeleton nodes.</param>
    /// <param name="cancellationToken">Cancels each node and child visit.</param>
    /// <returns>Every root in its original node order, including disconnected valid source trees.</returns>
    internal static int[] Roots(IReadOnlyList<SceneNode> nodes, CancellationToken cancellationToken)
    {
        var children = new bool[nodes.Count];
        foreach (var node in nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var child in node.Children)
            {
                cancellationToken.ThrowIfCancellationRequested();
                children[child] = true;
            }
        }
        var roots = new List<int>();
        for (var index = 0; index < children.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!children[index]) roots.Add(index);
        }
        return roots.ToArray();
    }

    /// <summary>Composes a complete parent forest iteratively, including forward references, and rejects cycles.</summary>
    /// <param name="locals">One qualified native rest matrix per bone.</param>
    /// <param name="parents">Validated parent indices, with minus one for each root.</param>
    /// <param name="cancellationToken">Cancels every traversal step.</param>
    /// <returns>Source-space world matrices before the separate application presentation basis.</returns>
    private static Matrix4x4[] ComposeRest(Matrix4x4[] locals, int[] parents, CancellationToken cancellationToken)
    {
        var worlds = new Matrix4x4[locals.Length];
        var states = new byte[locals.Length];
        var path = new List<int>();
        for (var start = 0; start < locals.Length; start++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = start;
            while (node >= 0 && states[node] == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                states[node] = 1;
                path.Add(node);
                node = parents[node];
            }
            if (node >= 0 && states[node] == 1)
                throw new NotSupportedException("Granny 1 native bind hierarchy contains a cycle.");
            for (var index = path.Count - 1; index >= 0; index--)
            {
                cancellationToken.ThrowIfCancellationRequested();
                node = path[index];
                worlds[node] = parents[node] < 0 ? locals[node]
                    : SceneGrannySrtMath.ComposeWorld(locals[node], worlds[parents[node]]);
                states[node] = 2;
            }
            path.Clear();
        }
        return worlds;
    }
}
