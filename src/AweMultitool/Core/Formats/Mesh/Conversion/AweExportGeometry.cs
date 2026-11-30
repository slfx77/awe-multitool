using System.Numerics;
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Applies AWE's stale-triangle export policy before strict shared scene validation.</summary>
internal static class AweExportGeometry
{
    /// <summary>Removes only unusable export geometry while retaining complete attributes and source index mappings.</summary>
    /// <param name="source">The stable source model, never modified.</param>
    /// <param name="token">Cancellation during triangle traversal and attribute copying.</param>
    /// <param name="retainOnlyReachable">Whether a legacy hierarchy projection also excludes otherwise valid unused geometry.</param>
    /// <returns>The source when no recovery is needed, otherwise an owned geometry snapshot sharing unchanged content.</returns>
    /// <exception cref="InvalidDataException">A reachable primitive has incomplete triples or retained attributes are incomplete.</exception>
    /// <remarks>Native source admission does not apply this policy. Time is O(nodes + edges + indices + copied attributes),
    /// with proportional auxiliary storage. Unreachable meshes retain provenance rather than causing export failures.</remarks>
    internal static LegacyModelDocument Prepare(LegacyModelDocument source, CancellationToken token, bool retainOnlyReachable = false)
    {
        token.ThrowIfCancellationRequested();
        if (!retainOnlyReachable && !RequiresRecovery(source, token)) return source;
        var visible = ReachableMeshes(source, token);
        var meshes = new List<ModelMesh>();
        var mapping = new int?[source.Meshes.Count];
        var metadata = new JsonArray();
        for (var index = 0; index < source.Meshes.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var original = source.Meshes[index];
            var mesh = new ModelMesh { Name = original.Name, FrameTimes = original.FrameTimes };
            var primitives = new JsonArray();
            if (visible[index])
                for (var primitiveIndex = 0; primitiveIndex < original.Primitives.Count; primitiveIndex++)
                {
                    token.ThrowIfCancellationRequested();
                    var prepared = PreparePrimitive(original.Primitives[primitiveIndex], primitiveIndex, primitives,
                        mesh.Primitives.Count, token);
                    if (prepared is not null) mesh.Primitives.Add(prepared);
                }
            if (mesh.Primitives.Count > 0)
            {
                mapping[index] = meshes.Count;
                meshes.Add(mesh);
            }
            metadata.Add(new JsonObject
            {
                ["sourceMesh"] = index,
                ["exportMesh"] = mapping[index],
                ["reachable"] = visible[index],
                ["primitives"] = primitives
            });
        }
        var extras = source.ExtrasJson is { } json
            ? JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Model metadata must be an object.")
            : new JsonObject();
        if (extras.ContainsKey("aweGeometryRecovery"))
            throw new InvalidDataException("Source metadata already declares AWE geometry recovery.");
        extras.Add("aweGeometryRecovery", new JsonObject { ["version"] = 1, ["meshes"] = metadata });
        var result = new LegacyModelDocument
        {
            Name = source.Name,
            SourceKind = source.SourceKind,
            SourceIdentity = source.SourceIdentity,
            AnimationSourceIdentity = source.AnimationSourceIdentity,
            ExtrasJson = SceneJson.Serialize(extras),
            Animation = source.Animation,
            TriangleCount = source.TriangleCount,
            RequiresLegacyBindExport = source.RequiresLegacyBindExport
        };
        foreach (var node in source.Nodes)
        {
            token.ThrowIfCancellationRequested();
            if (node.MeshIndex is not { } mesh) { result.Nodes.Add(node); continue; }
            var replacement = (uint)mesh < (uint)mapping.Length ? mapping[mesh] : null;
            var copy = new ModelNode
            {
                Name = node.Name,
                Transform = node.Transform,
                LegacyExportTransform = node.LegacyExportTransform,
                LocalTrs = node.LocalTrs,
                MeshIndex = replacement,
                SkinIndex = replacement is null ? null : node.SkinIndex,
                Sky = node.Sky,
                Billboard = node.Billboard,
                Flipbook = node.Flipbook
            };
            copy.ChildNodeIndices.AddRange(node.ChildNodeIndices);
            result.Nodes.Add(copy);
        }
        result.Meshes.AddRange(meshes);
        result.Scenes.AddRange(source.Scenes);
        result.Materials.AddRange(source.Materials);
        result.Textures.AddRange(source.Textures);
        result.Skins.AddRange(source.Skins);
        result.SkeletalAnimations.AddRange(source.SkeletalAnimations);
        result.Diagnostics.AddRange(source.Diagnostics);
        result.NativePreviewLimitations.AddRange(source.NativePreviewLimitations);
        token.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Detects the cases that previously required the tolerant application writer.</summary>
    /// <param name="source">The original mesh collection.</param>
    /// <param name="token">Cancellation during index scans.</param>
    /// <returns>Whether empty primitives or stale triangle references need normalization.</returns>
    private static bool RequiresRecovery(LegacyModelDocument source, CancellationToken token)
    {
        foreach (var primitives in source.Meshes.Select(static mesh => mesh.Primitives))
        {
            token.ThrowIfCancellationRequested();
            if (primitives.Count == 0) return true;
            foreach (var primitive in primitives)
            {
                token.ThrowIfCancellationRequested();
                if (primitive.Indices.Length == 0) return true;
                for (var index = 0; index < primitive.Indices.Length; index++)
                {
                    if ((index & 1023) == 0) token.ThrowIfCancellationRequested();
                    if ((uint)primitive.Indices[index] >= (uint)primitive.Vertices.Length) return true;
                }
            }
        }
        return false;
    }

    /// <summary>Finds geometry reached by the existing explicit-scene or implicit-root export walk.</summary>
    /// <param name="source">The original indexed hierarchy.</param>
    /// <param name="token">Cancellation during roots, nodes and edges.</param>
    /// <returns>One reachability flag per original mesh; repeated placements share geometry.</returns>
    private static bool[] ReachableMeshes(LegacyModelDocument source, CancellationToken token)
    {
        var meshes = new bool[source.Meshes.Count];
        var visited = new bool[source.Nodes.Count];
        IEnumerable<int> roots;
        if (source.Scenes.Count > 0) roots = source.Scenes.SelectMany(static scene => scene.RootNodeIndices);
        else if (source.Skins.Count == 0) roots = Enumerable.Range(0, source.Nodes.Count);
        else
        {
            var children = new HashSet<int>();
            foreach (var node in source.Nodes)
            {
                token.ThrowIfCancellationRequested();
                foreach (var child in node.ChildNodeIndices) children.Add(child);
            }
            roots = Enumerable.Range(0, source.Nodes.Count).Where(index => !children.Contains(index));
        }
        var pending = new Stack<int>();
        foreach (var root in roots)
        {
            token.ThrowIfCancellationRequested();
            pending.Push(root);
            while (pending.TryPop(out var index))
            {
                token.ThrowIfCancellationRequested();
                if ((uint)index >= (uint)visited.Length || visited[index]) continue;
                visited[index] = true;
                var node = source.Nodes[index];
                if (node.MeshIndex is { } mesh && (uint)mesh < (uint)meshes.Length) meshes[mesh] = true;
                foreach (var child in node.ChildNodeIndices) pending.Push(child);
            }
        }
        return meshes;
    }

    /// <summary>Retains valid triangles and compacts their complete vertex, morph and skin attribute domains together.</summary>
    /// <param name="source">The original primitive with triangle indices.</param>
    /// <param name="sourceIndex">Its original primitive identity.</param>
    /// <param name="metadata">Owned mesh provenance receiving retained source identities.</param>
    /// <param name="exportIndex">The next destination primitive identity.</param>
    /// <param name="token">Cancellation during triangles, vertices and morph targets.</param>
    /// <returns>A complete export primitive, or null when every triangle is unusable.</returns>
    /// <exception cref="InvalidDataException">Triangle tuples or retained attributes are incomplete.</exception>
    private static ModelPrimitive? PreparePrimitive(ModelPrimitive source, int sourceIndex, JsonArray metadata,
        int exportIndex, CancellationToken token)
    {
        if (source.Indices.Length % 3 != 0)
            throw new InvalidDataException($"Mesh primitive '{source.Name}' has {source.Indices.Length} indices; triangle indices must come in complete triples.");
        var indices = new List<int>();
        var vertices = new List<int>();
        var sourceTriangles = new JsonArray();
        var sourceVertices = new JsonArray();
        var vertexMap = new Dictionary<int, int>();
        for (var index = 0; index < source.Indices.Length; index += 3)
        {
            if ((index & 1023) == 0) token.ThrowIfCancellationRequested();
            var a = source.Indices[index]; var b = source.Indices[index + 1]; var c = source.Indices[index + 2];
            if ((uint)a >= (uint)source.Vertices.Length || (uint)b >= (uint)source.Vertices.Length ||
                (uint)c >= (uint)source.Vertices.Length) continue;
            sourceTriangles.Add((JsonNode?)JsonValue.Create(index / 3));
            for (var corner = 0; corner < 3; corner++)
            {
                var original = source.Indices[index + corner];
                if (!vertexMap.TryGetValue(original, out var mapped))
                {
                    mapped = vertices.Count;
                    vertexMap.Add(original, mapped);
                    vertices.Add(original);
                    sourceVertices.Add((JsonNode?)JsonValue.Create(original));
                }
                indices.Add(mapped);
            }
        }
        metadata.Add(new JsonObject
        {
            ["sourcePrimitive"] = sourceIndex,
            ["exportPrimitive"] = indices.Count == 0 ? null : exportIndex,
            ["sourceTriangleCount"] = source.Indices.Length / 3,
            ["sourceTriangles"] = sourceTriangles,
            ["sourceVertices"] = sourceVertices
        });
        if (indices.Count == 0) return null;
        var morphs = new Vector3[source.MorphTargets.Count][];
        for (var target = 0; target < morphs.Length; target++)
            morphs[target] = CopyVertices(source.MorphTargets[target], vertices, token);
        return new ModelPrimitive
        {
            Name = source.Name,
            MaterialIndex = source.MaterialIndex,
            Vertices = CopyVertices(source.Vertices, vertices, token),
            Indices = indices.ToArray(),
            MorphTargets = morphs,
            ExtrasJson = source.ExtrasJson,
            VertexSkin = source.VertexSkin is { } skin ? CopyVertices(skin, vertices, token) : null
        };
    }

    /// <summary>Copies retained attributes by original vertex identity without truncating complete skin rows.</summary>
    /// <typeparam name="T">The vertex, morph delta or complete binding value.</typeparam>
    /// <param name="source">The original per-vertex attribute domain.</param>
    /// <param name="vertices">Original vertex indices in retained export order.</param>
    /// <param name="token">Cancellation during bounded row copying.</param>
    /// <returns>An independently owned attribute array with the retained vertex order.</returns>
    /// <exception cref="InvalidDataException">A retained vertex lacks its corresponding attribute.</exception>
    private static T[] CopyVertices<T>(IReadOnlyList<T> source, List<int> vertices, CancellationToken token)
    {
        var result = new T[vertices.Count];
        for (var index = 0; index < result.Length; index++)
        {
            if ((index & 1023) == 0) token.ThrowIfCancellationRequested();
            if ((uint)vertices[index] >= (uint)source.Count)
                throw new InvalidDataException("A retained export vertex has an incomplete attribute domain.");
            result[index] = source[vertices[index]];
        }
        return result;
    }
}
