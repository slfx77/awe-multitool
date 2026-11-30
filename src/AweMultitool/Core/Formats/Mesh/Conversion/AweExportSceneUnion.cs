using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Preserves AWE's ordered scene-union policy before shared export validates the hierarchy.</summary>
internal static class AweExportSceneUnion
{
    /// <summary>Creates one export scene using the first depth-first visit of each original node identity.</summary>
    /// <param name="source">The unvalidated export snapshot with original scene and node order.</param>
    /// <param name="normalizeImplicitScene">Whether the synthetic fallback scene also requires the legacy first-visit walk.</param>
    /// <param name="cancellationToken">Cancellation observed throughout traversal and metadata copying.</param>
    /// <returns>An owned hierarchy retaining original indices, transforms, content and source-scene metadata.</returns>
    /// <exception cref="NotSupportedException">A visible skin or matrix animation depends on nodes absent from the union.</exception>
    /// <remarks>Native source adaptation does not call this method. Traversal costs O(V + E + R) time and
    /// O(V + E + R) auxiliary space for nodes, edges, roots and preserved metadata; encoded content is reused.</remarks>
    internal static ModelDocument Prepare(ModelDocument source, bool normalizeImplicitScene, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (source.Scenes.Count <= 1 && !normalizeImplicitScene) return source;
        var visited = new bool[source.Nodes.Count];
        var children = new List<int>[source.Nodes.Count];
        for (var index = 0; index < children.Length; index++) children[index] = [];
        var roots = new List<int>();
        foreach (var scene in source.Scenes)
        {
            foreach (var root in scene.RootNodeIndices)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if ((uint)root >= (uint)visited.Length || visited[root]) continue;
                roots.Add(root);
                Visit(source, root, visited, children, cancellationToken);
            }
        }
        RequireVisibleDependencies(source, visited, cancellationToken);

        // Preserve unused islands without allowing them to reparent an already selected node.
        var incoming = new int[visited.Length];
        for (var index = 0; index < source.Nodes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (visited[index]) continue;
            foreach (var child in source.Nodes[index].Children)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if ((uint)child < (uint)visited.Length && !visited[child]) incoming[child]++;
            }
        }
        for (var index = 0; index < visited.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!visited[index] && incoming[index] == 0) Visit(source, index, visited, children, cancellationToken);
        }
        for (var index = 0; index < visited.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!visited[index]) Visit(source, index, visited, children, cancellationToken);
        }

        var nodes = new SceneNode[source.Nodes.Count];
        var changedEdges = new JsonArray();
        for (var index = 0; index < nodes.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = source.Nodes[index];
            if (node.Children.SequenceEqual(children[index])) nodes[index] = node;
            else
            {
                changedEdges.Add(new JsonObject { ["node"] = index, ["children"] = Indices(node.Children, cancellationToken) });
                nodes[index] = node.LocalTrs is { } trs
                    ? new SceneNode(node.Name, trs, children[index], node.MeshIndex, node.ExtrasJson,
                        node.SkinIndex, node.Presentation, node.MorphWeights, node.CameraIndex)
                    {
                        Visible = node.Visible,
                        Role = node.Role,
                        Billboard = node.Billboard,
                        RestPoseProvenance = node.RestPoseProvenance,
                        WorldComposition = node.WorldComposition
                    }
                    : new SceneNode(node.Name, node.LocalTransform, children[index], node.MeshIndex, node.ExtrasJson,
                        node.SkinIndex, node.Presentation, node.MorphWeights, node.CameraIndex)
                    {
                        Visible = node.Visible,
                        Role = node.Role,
                        Billboard = node.Billboard,
                        RestPoseProvenance = node.RestPoseProvenance,
                        WorldComposition = node.WorldComposition
                    };
            }
        }
        var sourceScenes = new JsonArray();
        for (var index = 0; index < source.Scenes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var scene = source.Scenes[index];
            var metadata = new JsonObject
            {
                ["scene"] = index,
                ["name"] = scene.Name,
                ["roots"] = Indices(scene.RootNodeIndices, cancellationToken)
            };
            if (scene.ExtrasJson is not null) metadata["extras"] = JsonNode.Parse(scene.ExtrasJson);
            sourceScenes.Add(metadata);
        }
        var unionMetadata = new JsonObject
        {
            ["aweSceneUnion"] = new JsonObject
            {
                ["version"] = 1,
                ["sourceScenes"] = sourceScenes,
                ["sourceChildren"] = changedEdges
            }
        };
        return new ModelDocument(source.SourceFormat, source.Name,
            [new SceneDefinition(source.Name, roots, SceneJson.Serialize(unionMetadata))], nodes, source.Meshes,
            source.Materials, source.Images, source.Samplers, source.Animations, sourceIdentity: source.SourceIdentity,
            extrasJson: source.ExtrasJson, skins: source.Skins, diagnostics: source.Diagnostics, units: source.Units,
            sourceBasis: source.SourceBasis, nativeStates: source.NativeStates, layerSets: source.LayerSets,
            palettes: source.Palettes, cameras: source.Cameras)
        { SourceProvenance = source.SourceProvenance, ReflectedFaces = source.ReflectedFaces };
    }

    /// <summary>Traverses one subtree in authored child order with an O(depth) explicit stack.</summary>
    /// <param name="source">The original indexed hierarchy.</param>
    /// <param name="root">A valid node not previously visited.</param>
    /// <param name="visited">Global first-visit state shared by all roots.</param>
    /// <param name="children">Accepted edges, excluding repeated, cyclic and invalid references as in the legacy walk.</param>
    /// <param name="cancellationToken">Cancellation observed at each edge.</param>
    private static void Visit(ModelDocument source, int root, bool[] visited, List<int>[] children,
        CancellationToken cancellationToken)
    {
        var pending = new Stack<(int Node, int NextChild)>();
        visited[root] = true;
        pending.Push((root, 0));
        while (pending.TryPop(out var frame))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var authored = source.Nodes[frame.Node].Children;
            if (frame.NextChild == authored.Count) continue;
            pending.Push((frame.Node, frame.NextChild + 1));
            var child = authored[frame.NextChild];
            if ((uint)child >= (uint)visited.Length || visited[child]) continue;
            visited[child] = true;
            children[frame.Node].Add(child);
            pending.Push((child, 0));
        }
    }

    /// <summary>Refuses incomplete skin or matrix output instead of changing its bind hierarchy or dropping geometry.</summary>
    /// <param name="source">The source palettes and animation targets.</param>
    /// <param name="visible">Nodes reached by the ordered union, before visiting unused islands.</param>
    /// <param name="cancellationToken">Cancellation observed during dependency scans.</param>
    private static void RequireVisibleDependencies(ModelDocument source, bool[] visible, CancellationToken cancellationToken)
    {
        var hasGeometry = false;
        for (var index = 0; index < source.Nodes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!visible[index]) continue;
            hasGeometry |= source.Nodes[index].MeshIndex is { } mesh &&
                (uint)mesh < (uint)source.Meshes.Count &&
                source.Meshes[mesh].Primitives.Any(static primitive => primitive.Indices.Count >= 3);
            if (source.Nodes[index].SkinIndex is not { } skin) continue;
            if ((uint)skin >= (uint)source.Skins.Count) throw new InvalidDataException("An export node references an invalid skin.");
            foreach (var joint in source.Skins[skin].JointNodeIndices)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if ((uint)joint >= (uint)visible.Length || !visible[joint])
                    throw new NotSupportedException("The export scene union omits a joint required by a visible skin.");
            }
        }
        if (!hasGeometry) return;
        foreach (var clip in source.Animations)
        {
            foreach (var nodeIndex in clip.MatrixTracks.Select(static track => track.NodeIndex))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if ((uint)nodeIndex >= (uint)visible.Length || !visible[nodeIndex])
                    throw new NotSupportedException("The export scene union omits a matrix animation target.");
            }
        }
    }

    /// <summary>Copies original references to metadata without repairing or reordering them.</summary>
    /// <param name="indices">Authored roots or children, including duplicate or invalid references.</param>
    /// <param name="cancellationToken">Cancellation observed for each copied index.</param>
    /// <returns>A newly owned JSON array retaining exact input order.</returns>
    private static JsonArray Indices(IReadOnlyList<int> indices, CancellationToken cancellationToken)
    {
        var result = new JsonArray();
        foreach (var index in indices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Add((JsonNode?)JsonValue.Create(index));
        }
        return result;
    }
}
