// SPDX-License-Identifier: 0BSD
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Composition;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Projects explicit outfit scene dependencies and rigid parent links onto the selected base rig.</summary>
internal static class BfbbOutfitGraph
{
    private const string MetadataKey = "aweBfbbSceneDependencies";

    /// <summary>Preserves source graph indices while making the outfit's selected base-joint dependencies explicit.</summary>
    /// <param name="composed">The already validated two-source composition before its outfit palette is replaced.</param>
    /// <param name="baseMap">The existing base placement and original indexed ranges.</param>
    /// <param name="outfitMap">The existing outfit placement and original indexed ranges.</param>
    /// <param name="mappedBaseJointNodes">Absolute base node indices in the outfit's original palette order.</param>
    /// <param name="cancellationToken">Cancels before allocation and between graph, controller and scene rows.</param>
    /// <returns>Private node and scene arrays; the composed input and its original sources remain unchanged.</returns>
    /// <exception cref="ArgumentException">The mapping does not address one complete outfit palette in the base range.</exception>
    /// <exception cref="NotSupportedException">Rigid reparenting would change inherited visibility or presentation, or metadata exceeds its budget.</exception>
    /// <remarks>Common rigid attachments keep their existing source inverse and palette ordinal. Only their parent
    /// link changes; transform channels on base joints continue driving the original palette kernel. Hidden,
    /// layer-controlled, visibility-animated or camera-dependent ancestor behavior remains explicitly unsupported.
    /// Work/storage are O(N + E + P + B + S) for admitted nodes, edges, property tracks, joints and scene roots,
    /// plus copying already bounded extras. No source, job or lifetime owner is acquired.</remarks>
    internal static (SceneNode[] Nodes, SceneDefinition[] Scenes) Repair(ModelDocument composed,
        ModelCompositionMap baseMap, ModelCompositionMap outfitMap, IReadOnlyList<int> mappedBaseJointNodes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(composed);
        ArgumentNullException.ThrowIfNull(baseMap);
        ArgumentNullException.ThrowIfNull(outfitMap);
        ArgumentNullException.ThrowIfNull(mappedBaseJointNodes);
        cancellationToken.ThrowIfCancellationRequested();
        if (outfitMap.Placement.Model.Skins.Count != 1 ||
            mappedBaseJointNodes.Count != outfitMap.Placement.Model.Skins[0].JointNodeIndices.Count)
            throw new ArgumentException("BFBB graph repair requires one complete mapped outfit palette.", nameof(mappedBaseJointNodes));
        foreach (var joint in mappedBaseJointNodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (joint < baseMap.NodeOffset || joint - (long)baseMap.NodeOffset >= baseMap.Placement.Model.Nodes.Count)
                throw new ArgumentException("A mapped outfit joint is outside the selected base graph.", nameof(mappedBaseJointNodes));
        }
        var nodes = composed.Nodes.ToArray();
        var scenes = composed.Scenes.ToArray();
        var rigidNodes = new List<int>();
        for (var index = 0; index < outfitMap.Placement.Model.Nodes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var absolute = outfitMap.NodeOffset + index;
            if (nodes[absolute].RigidSkinBinding is not null) rigidNodes.Add(absolute);
        }
        if (rigidNodes.Count != 0)
            ReparentRigid(composed, nodes, rigidNodes, outfitMap.SkinOffset, mappedBaseJointNodes, cancellationToken);
        var baseSceneIndex = baseMap.SceneOffset + baseMap.Placement.SceneIndex;
        var dependencies = composed.Scenes[baseSceneIndex].RootNodeIndices;
        for (var index = 0; index < outfitMap.Placement.Model.Scenes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sceneIndex = outfitMap.SceneOffset + index;
            scenes[sceneIndex] = ProjectScene(scenes[sceneIndex], dependencies, baseSceneIndex,
                rigidNodes.Count != 0, cancellationToken);
        }
        if (rigidNodes.Count != 0)
            for (var index = 0; index < baseMap.Placement.Model.Scenes.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sceneIndex = baseMap.SceneOffset + index;
                scenes[sceneIndex] = ProjectScene(scenes[sceneIndex], [], baseSceneIndex, true, cancellationToken);
            }
        cancellationToken.ThrowIfCancellationRequested();
        return (nodes, scenes);
    }

    /// <summary>Moves each common rigid attachment once, retaining child order and every original node field.</summary>
    private static void ReparentRigid(ModelDocument composed, SceneNode[] nodes, IReadOnlyList<int> rigidNodes,
        int outfitSkin, IReadOnlyList<int> mapped, CancellationToken token)
    {
        var parents = new int[nodes.Length];
        Array.Fill(parents, -1);
        for (var index = 0; index < nodes.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var child in nodes[index].Children)
            {
                token.ThrowIfCancellationRequested();
                parents[child] = index;
            }
        }
        var restricted = AncestorRestrictions(composed, parents, token);
        var moved = new HashSet<int>();
        var affected = new HashSet<int>();
        var additions = new Dictionary<int, List<int>>();
        foreach (var index in rigidNodes)
        {
            token.ThrowIfCancellationRequested();
            var binding = nodes[index].RigidSkinBinding!;
            if (binding.SkinIndex != outfitSkin || (uint)binding.JointIndex >= (uint)mapped.Count || parents[index] < 0)
                throw new ArgumentException("A rigid outfit attachment lacks its original selected palette parent.", nameof(composed));
            var parent = parents[index];
            var target = mapped[binding.JointIndex];
            var restriction = restricted[parent] | restricted[target];
            if (restriction != 0)
                throw new NotSupportedException("BFBB rigid outfit reparenting cannot preserve " + (restriction switch
                {
                    var flags when (flags & 1) != 0 => "hidden ancestor visibility",
                    var flags when (flags & 2) != 0 => "ancestor billboard, sky or flipbook presentation",
                    var flags when (flags & 4) != 0 => "animated ancestor visibility",
                    _ => "ancestor layer visibility"
                }) + "; the original outfit is retained without guessing a projection.");
            moved.Add(index);
            affected.Add(parent);
            affected.Add(target);
            if (!additions.TryGetValue(target, out var children)) additions[target] = children = [];
            children.Add(index);
        }
        foreach (var parent in affected)
        {
            token.ThrowIfCancellationRequested();
            var children = new List<int>();
            foreach (var child in nodes[parent].Children)
            {
                token.ThrowIfCancellationRequested();
                if (!moved.Contains(child)) children.Add(child);
            }
            if (additions.TryGetValue(parent, out var appended)) children.AddRange(appended);
            nodes[parent] = CopyNode(nodes[parent], children);
        }
    }

    /// <summary>Propagates only behavior that cannot safely move between two distinct source ancestries.</summary>
    private static int[] AncestorRestrictions(ModelDocument composed, int[] parents, CancellationToken token)
    {
        var restricted = new int[parents.Length];
        for (var index = 0; index < parents.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var node = composed.Nodes[index];
            if (!node.Visible) restricted[index] |= 1;
            if (node.Billboard is not null || node.Presentation is { IsSky: true } ||
                node.Presentation?.Billboard is not (null or SceneBillboardMode.None) || node.Presentation?.Flipbook is not null)
                restricted[index] |= 2;
        }
        foreach (var tracks in composed.Animations.Select(static clip => clip.PropertyTracks))
            for (var trackIndex = 0; trackIndex < tracks.Count; trackIndex++)
            {
                token.ThrowIfCancellationRequested();
                var target = tracks[trackIndex].Target;
                if (target.Kind == ScenePropertyKind.NodeVisibility) restricted[target.Index] |= 4;
            }
        foreach (var layer in composed.LayerSets)
            foreach (var node in layer.Members)
            {
                token.ThrowIfCancellationRequested();
                restricted[node] |= 8;
            }
        var pending = new Stack<int>();
        for (var index = 0; index < parents.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            if (parents[index] < 0) pending.Push(index);
        }
        while (pending.TryPop(out var parent))
        {
            token.ThrowIfCancellationRequested();
            foreach (var child in composed.Nodes[parent].Children)
            {
                token.ThrowIfCancellationRequested();
                restricted[child] |= restricted[parent];
                pending.Push(child);
            }
        }
        return restricted;
    }

    /// <summary>Retains original scene roots/extras and marks added base dependencies as an application projection.</summary>
    private static SceneDefinition ProjectScene(SceneDefinition scene, IReadOnlyList<int> dependencies,
        int baseSceneIndex, bool reparentedRigid, CancellationToken token)
    {
        // Each nonnegative Int32 contributes at most ten digits and one comma. Reuse the existing native
        // metadata budget for this new annotation before allocating any JSON arrays; source extras stay intact.
        if (256L + 11L * (scene.RootNodeIndices.Count + (long)dependencies.Count) > SceneNativeState.MaximumPayloadCharacters)
            throw new NotSupportedException("BFBB projected scene roots exceed the bounded native metadata allowance.");
        var roots = scene.RootNodeIndices.ToList();
        var present = new HashSet<int>(roots);
        var original = new JsonArray();
        foreach (var root in roots)
        {
            token.ThrowIfCancellationRequested();
            original.Add((JsonNode?)JsonValue.Create(root));
        }
        var added = new JsonArray();
        foreach (var root in dependencies)
        {
            token.ThrowIfCancellationRequested();
            if (!present.Add(root)) continue;
            roots.Add(root);
            added.Add((JsonNode?)JsonValue.Create(root));
        }
        var extras = scene.ExtrasJson is null ? new JsonObject() : JsonNode.Parse(scene.ExtrasJson)!.AsObject();
        if (extras.ContainsKey(MetadataKey))
            throw new NotSupportedException("BFBB source scene already declares projected dependency metadata; no original field is overwritten.");
        extras.Add(MetadataKey, new JsonObject
        {
            ["version"] = 1,
            ["policy"] = "explicit-base-rig-dependency-projection",
            ["baseScene"] = baseSceneIndex,
            ["originalRoots"] = original,
            ["addedRoots"] = added,
            ["rigidAttachmentsReparented"] = reparentedRigid
        });
        token.ThrowIfCancellationRequested();
        return new SceneDefinition(scene.Name, roots, SceneJson.Serialize(extras));
    }

    /// <summary>Copies a changed parent's complete authored transform form, source declarations and independent flags.</summary>
    private static SceneNode CopyNode(SceneNode source, IReadOnlyList<int> children)
    {
        if (source.Granny2Transform is { } granny)
            return new SceneNode(source.Name, granny, children, source.MeshIndex, source.ExtrasJson, source.SkinIndex,
                source.Presentation, source.MorphWeights, source.CameraIndex)
            {
                Visible = source.Visible,
                Role = source.Role,
                Billboard = source.Billboard,
                RestPoseProvenance = source.RestPoseProvenance,
                WorldComposition = source.WorldComposition,
                RigidSkinBinding = source.RigidSkinBinding
            };
        if (source.LocalLinearTrs is { } linear)
            return new SceneNode(source.Name, linear, children, source.MeshIndex, source.ExtrasJson, source.SkinIndex,
                source.Presentation, source.MorphWeights, source.CameraIndex)
            {
                Visible = source.Visible,
                Role = source.Role,
                Billboard = source.Billboard,
                RestPoseProvenance = source.RestPoseProvenance,
                WorldComposition = source.WorldComposition,
                RigidSkinBinding = source.RigidSkinBinding
            };
        if (source.LocalTrs is { } trs)
            return new SceneNode(source.Name, trs, children, source.MeshIndex, source.ExtrasJson, source.SkinIndex,
                source.Presentation, source.MorphWeights, source.CameraIndex)
            {
                Visible = source.Visible,
                Role = source.Role,
                Billboard = source.Billboard,
                RestPoseProvenance = source.RestPoseProvenance,
                WorldComposition = source.WorldComposition,
                RigidSkinBinding = source.RigidSkinBinding
            };
        return new SceneNode(source.Name, source.LocalTransform, children, source.MeshIndex, source.ExtrasJson, source.SkinIndex,
            source.Presentation, source.MorphWeights, source.CameraIndex)
        {
            Visible = source.Visible,
            Role = source.Role,
            Billboard = source.Billboard,
            RestPoseProvenance = source.RestPoseProvenance,
            WorldComposition = source.WorldComposition,
            RigidSkinBinding = source.RigidSkinBinding
        };
    }
}
