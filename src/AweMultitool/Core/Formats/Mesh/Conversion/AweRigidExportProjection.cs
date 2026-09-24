using System.Numerics;
using System.Text.Json.Nodes;
using SharpGLTF.Transforms;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Retains the historical rigid world-placement policy without using an application-owned glTF writer.</summary>
internal static class AweRigidExportProjection
{
    /// <summary>Flattens selected rigid placements only when every emitted world matrix fits ordinary glTF.</summary>
    /// <param name="source">An export snapshot whose incomplete attributes and stale triangles have already been prepared.</param>
    /// <param name="prepared">The independently owned hierarchy, or the unchanged source when projection is unsupported.</param>
    /// <param name="token">Cancellation observed during traversal, hierarchy copying and provenance construction.</param>
    /// <returns>Whether the rigid placements can use the shared writer without approximating their transforms.</returns>
    /// <remarks>Original node indices survive as unused placeholders where needed by compatibility metadata.
    /// Native source/file preparation does not apply this policy. Time and auxiliary space are O(nodes + edges + roots);
    /// geometry, materials and animation buffers are borrowed without mutation.</remarks>
    /// <exception cref="InvalidDataException">Source metadata is malformed or already declares this projection.</exception>
    internal static bool TryPrepare(LegacyModelDocument source, out LegacyModelDocument prepared, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        prepared = source;
        if (source.Skins.Count != 0 || source.SkeletalAnimations.Count != 0) return false;
        var nodes = new ModelNode[source.Nodes.Count];
        var visited = new bool[nodes.Length];
        var roots = new List<int>();
        var pending = new Stack<(int Node, Matrix4x4 Parent, bool Sky)>();
        if (source.Scenes.Count > 0)
        {
            for (var scene = source.Scenes.Count - 1; scene >= 0; scene--)
            {
                token.ThrowIfCancellationRequested();
                var authored = source.Scenes[scene].RootNodeIndices;
                for (var root = authored.Count - 1; root >= 0; root--)
                {
                    token.ThrowIfCancellationRequested();
                    pending.Push((authored[root], Matrix4x4.Identity, false));
                }
            }
        }
        else
        {
            for (var index = nodes.Length - 1; index >= 0; index--)
            {
                token.ThrowIfCancellationRequested();
                pending.Push((index, Matrix4x4.Identity, false));
            }
        }
        while (pending.TryPop(out var frame))
        {
            token.ThrowIfCancellationRequested();
            if ((uint)frame.Node >= (uint)nodes.Length || visited[frame.Node]) continue;
            visited[frame.Node] = true;
            var original = source.Nodes[frame.Node];
            var world = original.Transform * frame.Parent;
            var sky = frame.Sky || original.Sky;
            if (original.MeshIndex is { } mesh && (uint)mesh < (uint)source.Meshes.Count &&
                source.Meshes[mesh].Primitives.Any(static primitive => primitive.Indices.Length >= 3))
            {
                if (!Matrix4x4Factory.IsValid(world, Matrix4x4Factory.MatrixCheck.LocalTransform)) return false;
                nodes[frame.Node] = new ModelNode { Name = original.Name, MeshIndex = mesh, Transform = world,
                    Sky = sky, Billboard = original.Billboard, Flipbook = original.Flipbook };
                roots.Add(frame.Node);
            }
            for (var child = original.ChildNodeIndices.Count - 1; child >= 0; child--)
            {
                token.ThrowIfCancellationRequested();
                pending.Push((original.ChildNodeIndices[child], world, sky));
            }
        }

        var metadata = new JsonArray();
        for (var index = 0; index < nodes.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var original = source.Nodes[index];
            // JSON provenance cannot represent nonfinite values; retain the existing failure/omission policy.
            if (!SceneAffineTransform.IsFiniteAffine(original.Transform)) return false;
            var exported = nodes[index] is not null;
            nodes[index] ??= new ModelNode { Name = original.Name };
            metadata.Add(new JsonObject { ["sourceNode"] = index, ["sourceMesh"] = original.MeshIndex,
                ["sourceTransform"] = Matrix(original.Transform), ["sourceChildren"] = Indices(original.ChildNodeIndices, token),
                ["exported"] = exported });
        }
        var scenes = new JsonArray();
        foreach (var scene in source.Scenes)
        {
            token.ThrowIfCancellationRequested();
            scenes.Add(new JsonObject { ["name"] = scene.Name, ["roots"] = Indices(scene.RootNodeIndices, token) });
        }
        var extras = source.ExtrasJson is { } json
            ? JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Model source metadata must be an object.")
            : new JsonObject();
        const string key = "aweRigidExportProjection";
        if (extras.ContainsKey(key)) throw new InvalidDataException("Source metadata already declares rigid export projection.");
        extras.Add(key, new JsonObject { ["version"] = 1, ["policy"] = "composed-rigid-world",
            ["nodes"] = metadata, ["sourceScenes"] = scenes });
        var result = new LegacyModelDocument { Name = source.Name, SourceKind = source.SourceKind,
            SourceIdentity = source.SourceIdentity, AnimationSourceIdentity = source.AnimationSourceIdentity,
            ExtrasJson = SceneJson.Serialize(extras), Animation = source.Animation, TriangleCount = source.TriangleCount,
            RequiresLegacyBindExport = source.RequiresLegacyBindExport };
        result.Nodes.AddRange(nodes);
        var outputScene = new ModelScene { Name = source.Name };
        outputScene.RootNodeIndices.AddRange(roots);
        result.Scenes.Add(outputScene);
        result.Meshes.AddRange(source.Meshes);
        result.Materials.AddRange(source.Materials);
        result.Textures.AddRange(source.Textures);
        result.Diagnostics.AddRange(source.Diagnostics);
        result.NativePreviewLimitations.AddRange(source.NativePreviewLimitations);
        token.ThrowIfCancellationRequested();
        prepared = result;
        return true;
    }

    /// <summary>Copies original root or child references, including repeated or stale indices.</summary>
    /// <param name="values">The original ordered references.</param>
    /// <param name="token">Cancellation checked at every reference.</param>
    /// <returns>An owned JSON array retaining the source traversal inputs.</returns>
    private static JsonArray Indices(List<int> values, CancellationToken token)
    {
        var result = new JsonArray();
        foreach (var value in values)
        {
            token.ThrowIfCancellationRequested();
            result.Add(value);
        }
        return result;
    }

    /// <summary>Retains the original sixteen row-vector matrix components without decomposition.</summary>
    /// <param name="value">An original local transform.</param>
    /// <returns>The owned source matrix for projection provenance.</returns>
    private static JsonArray Matrix(Matrix4x4 value) => new(value.M11, value.M12, value.M13, value.M14,
        value.M21, value.M22, value.M23, value.M24, value.M31, value.M32, value.M33, value.M34,
        value.M41, value.M42, value.M43, value.M44);
}
