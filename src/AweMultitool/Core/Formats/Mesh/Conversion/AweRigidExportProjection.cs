using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using SharpGLTF.Transforms;
using SharpGLTF.Validation;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Retains the historical rigid world-placement policy without using an application-owned glTF writer.</summary>
internal static class AweRigidExportProjection
{
    /// <summary>Flattens selected rigid placements only when every emitted world matrix fits ordinary glTF.</summary>
    /// <param name="source">A prepared export snapshot, or the original rigid source when legacy policy is requested.</param>
    /// <param name="prepared">The independently owned hierarchy, or the unchanged source when projection is unsupported.</param>
    /// <param name="token">Cancellation observed during traversal, hierarchy copying and provenance construction.</param>
    /// <param name="legacyRigidPolicy">Whether to reproduce the old rigid traversal before inspecting unused geometry,
    /// ignoring standard skeletal clips, separate TRS declarations and vertex skin bindings.</param>
    /// <returns>Whether the rigid placements can use the shared writer without approximating their transforms.</returns>
    /// <remarks>Original node indices survive as unused placeholders where needed by compatibility metadata.
    /// Native source preparation does not apply this policy. Default behavior requires already prepared geometry.
    /// Legacy policy inspects triangle references only on reached meshes, replaces unused meshes with empty indexed
    /// placeholders, and leaves selected geometry buffers for later attribute defaults and triangle recovery.
    /// Ignored original transforms use exact float-bit metadata when ordinary JSON numbers cannot retain them.
    /// Work is linear in nodes, edges, roots, primitives and inspected triangle references; source buffers are never mutated.</remarks>
    /// <exception cref="InvalidDataException">Source metadata is malformed or already declares this projection.</exception>
    /// <exception cref="ArgumentException">Legacy policy encounters a nonfinite, nonaffine or singular emitted world matrix.</exception>
    /// <exception cref="DataException">A guarded emitted world matrix cannot be decomposed for ordinary glTF.</exception>
    internal static bool TryPrepare(LegacyModelDocument source, out LegacyModelDocument prepared, CancellationToken token,
        bool legacyRigidPolicy = false)
    {
        token.ThrowIfCancellationRequested();
        prepared = source;
        if (source.Skins.Count != 0 || !legacyRigidPolicy && source.SkeletalAnimations.Count != 0) return false;
        var nodes = new ModelNode[source.Nodes.Count];
        var visited = new bool[nodes.Length];
        var roots = new List<int>();
        var drawableMeshes = new Dictionary<int, bool>();
        var selectedMeshes = new bool[source.Meshes.Count];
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
                (legacyRigidPolicy ? HasDrawableTriangles(source.Meshes[mesh], mesh, drawableMeshes, token) :
                    source.Meshes[mesh].Primitives.Any(static primitive => primitive.Indices.Length >= 3)))
            {
                if (legacyRigidPolicy)
                    Matrix4x4Factory.GuardMatrix("matrix", world, Matrix4x4Factory.MatrixCheck.WorldTransform);
                else if (!Matrix4x4Factory.IsValid(world, Matrix4x4Factory.MatrixCheck.LocalTransform)) return false;
                nodes[frame.Node] = new ModelNode
                {
                    Name = original.Name,
                    MeshIndex = mesh,
                    Transform = world,
                    Sky = sky,
                    Billboard = original.Billboard,
                    Flipbook = original.Flipbook
                };
                roots.Add(frame.Node);
                selectedMeshes[mesh] = true;
            }
            for (var child = original.ChildNodeIndices.Count - 1; child >= 0; child--)
            {
                token.ThrowIfCancellationRequested();
                pending.Push((original.ChildNodeIndices[child], world, sky));
            }
        }

        if (legacyRigidPolicy)
        {
            // Historical node construction guarded every emitted matrix before schema decomposition ran.
            var validation = new ValidationResult(null, ValidationMode.Strict).GetContext();
            foreach (var index in roots)
            {
                token.ThrowIfCancellationRequested();
                validation.IsMatrix4x3(("nodes.matrix", index), nodes[index].Transform);
            }
            if (roots.Count == 0)
            {
                prepared = CopyDocument(source, source.ExtrasJson, token);
                prepared.Scenes.Add(new ModelScene { Name = source.Name });
                return true;
            }
        }

        var metadata = new JsonArray();
        for (var index = 0; index < nodes.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var original = source.Nodes[index];
            var ordinaryMatrix = SceneAffineTransform.IsFiniteAffine(original.Transform);
            if (!legacyRigidPolicy && !ordinaryMatrix) return false;
            var exported = nodes[index] is not null;
            nodes[index] ??= new ModelNode { Name = original.Name };
            var row = new JsonObject
            {
                ["sourceNode"] = index,
                ["sourceMesh"] = original.MeshIndex,
                ["sourceTransform"] = Matrix(original.Transform, exactBits: !ordinaryMatrix),
                ["sourceChildren"] = Indices(original.ChildNodeIndices, token),
                ["exported"] = exported
            };
            if (legacyRigidPolicy)
            {
                row["visited"] = visited[index];
                row["ignoredSkinIndex"] = original.SkinIndex;
                if (original.LocalTrs is { } trs)
                    row["ignoredLocalTrs"] = new JsonObject
                    {
                        ["translation"] = Floats([trs.Translation.X, trs.Translation.Y, trs.Translation.Z]),
                        ["rotation"] = Floats([trs.Rotation.X, trs.Rotation.Y, trs.Rotation.Z, trs.Rotation.W]),
                        ["scale"] = Floats([trs.Scale.X, trs.Scale.Y, trs.Scale.Z])
                    };
                if (original.LegacyExportTransform is { } legacy)
                    row["ignoredLegacyExportTransform"] = Matrix(legacy, exactBits: true);
            }
            metadata.Add(row);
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
        var projection = new JsonObject
        {
            ["version"] = 1,
            ["policy"] = "composed-rigid-world",
            ["nodes"] = metadata,
            ["sourceScenes"] = scenes
        };
        if (legacyRigidPolicy)
        {
            projection["legacyRigidPolicy"] = true;
            projection["sourceKind"] = (int)source.SourceKind;
            projection["ignoredSkeletalAnimations"] = IgnoredClips(source, token);
        }
        extras.Add(key, projection);
        var result = CopyDocument(source, source.ExtrasJson, token);
        result.Nodes.AddRange(nodes);
        var outputScene = new ModelScene { Name = source.Name };
        outputScene.RootNodeIndices.AddRange(roots);
        result.Scenes.Add(outputScene);
        if (legacyRigidPolicy) projection["meshes"] = ProjectMeshes(source, selectedMeshes, result, token);
        else result.Meshes.AddRange(source.Meshes);
        result.ExtrasJson = SceneJson.Serialize(extras);
        token.ThrowIfCancellationRequested();
        prepared = result;
        return true;
    }

    /// <summary>Checks only reached meshes, retaining the legacy complete-triple failure and stale-index omission.</summary>
    /// <param name="mesh">The original mesh reached by a selected source node.</param>
    /// <param name="index">The original mesh index used to share the scan across instances.</param>
    /// <param name="cache">Previously inspected mesh indices and their drawable results.</param>
    /// <param name="token">Cancellation checked for each primitive and triangle.</param>
    /// <returns>Whether at least one complete triangle references three existing vertices.</returns>
    private static bool HasDrawableTriangles(ModelMesh mesh, int index, Dictionary<int, bool> cache, CancellationToken token)
    {
        if (cache.TryGetValue(index, out var drawable)) return drawable;
        foreach (var primitive in mesh.Primitives)
        {
            token.ThrowIfCancellationRequested();
            if (primitive.Indices.Length % 3 != 0)
                throw new InvalidDataException($"Mesh primitive '{primitive.Name}' has {primitive.Indices.Length} indices; triangle indices must come in complete triples.");
            for (var offset = 0; offset < primitive.Indices.Length; offset += 3)
            {
                token.ThrowIfCancellationRequested();
                drawable |= (uint)primitive.Indices[offset] < (uint)primitive.Vertices.Length &&
                    (uint)primitive.Indices[offset + 1] < (uint)primitive.Vertices.Length &&
                    (uint)primitive.Indices[offset + 2] < (uint)primitive.Vertices.Length;
            }
        }
        cache.Add(index, drawable);
        return drawable;
    }

    /// <summary>Copies document fields that remain meaningful after rigid hierarchy and clip projection.</summary>
    /// <param name="source">The unchanged source whose scalar values and presentation resources are retained.</param>
    /// <param name="extras">The source or prepared metadata to attach to the new document shell.</param>
    /// <param name="token">Cancellation checked before returning the owned shell.</param>
    /// <returns>A document sharing materials, textures and diagnostics, with empty hierarchy, mesh and clip collections.</returns>
    private static LegacyModelDocument CopyDocument(LegacyModelDocument source, string? extras, CancellationToken token)
    {
        var result = new LegacyModelDocument
        {
            Name = source.Name,
            SourceKind = source.SourceKind,
            SourceIdentity = source.SourceIdentity,
            AnimationSourceIdentity = source.AnimationSourceIdentity,
            ExtrasJson = extras,
            Animation = source.Animation,
            TriangleCount = source.TriangleCount,
            RequiresLegacyBindExport = source.RequiresLegacyBindExport
        };
        result.Materials.AddRange(source.Materials);
        result.Textures.AddRange(source.Textures);
        result.Diagnostics.AddRange(source.Diagnostics);
        result.NativePreviewLimitations.AddRange(source.NativePreviewLimitations);
        token.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Strips unused attachments and ignored rigid skin rows while borrowing every retained geometry buffer.</summary>
    /// <param name="source">The original mesh domain and its retained clock identities.</param>
    /// <param name="selected">Whether each original mesh has a drawable attachment in the projected traversal.</param>
    /// <param name="result">The owned document receiving one selected shell or empty placeholder per source mesh.</param>
    /// <param name="token">Cancellation checked while copying mesh shells and recording ignored skin domains.</param>
    /// <returns>Owned provenance identifying selected meshes and ignored source skin-row counts.</returns>
    private static JsonArray ProjectMeshes(LegacyModelDocument source, bool[] selected, LegacyModelDocument result,
        CancellationToken token)
    {
        var rows = new JsonArray();
        var copies = new Dictionary<ModelMesh, ModelMesh>();
        for (var index = 0; index < source.Meshes.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var mesh = source.Meshes[index];
            var ignored = new JsonArray();
            for (var primitive = 0; primitive < mesh.Primitives.Count; primitive++)
            {
                token.ThrowIfCancellationRequested();
                if (mesh.Primitives[primitive].VertexSkin is { } skin)
                    ignored.Add(new JsonObject { ["sourcePrimitive"] = primitive, ["sourceRowCount"] = skin.Count });
            }
            rows.Add(new JsonObject
            {
                ["sourceMesh"] = index,
                ["name"] = mesh.Name,
                ["exported"] = selected[index],
                ["ignoredVertexSkin"] = ignored
            });
            if (!selected[index])
            {
                result.Meshes.Add(new ModelMesh { Name = mesh.Name, FrameTimes = mesh.FrameTimes });
                continue;
            }
            if (ignored.Count == 0) { result.Meshes.Add(mesh); continue; }
            if (!copies.TryGetValue(mesh, out var copy))
            {
                copy = new ModelMesh { Name = mesh.Name, FrameTimes = mesh.FrameTimes };
                foreach (var primitive in mesh.Primitives)
                {
                    token.ThrowIfCancellationRequested();
                    copy.Primitives.Add(primitive.VertexSkin is null ? primitive : new ModelPrimitive
                    {
                        Name = primitive.Name,
                        MaterialIndex = primitive.MaterialIndex,
                        Vertices = primitive.Vertices,
                        Indices = primitive.Indices,
                        MorphTargets = primitive.MorphTargets,
                        ExtrasJson = primitive.ExtrasJson
                    });
                }
                copies.Add(mesh, copy);
            }
            result.Meshes.Add(copy);
        }
        return rows;
    }

    /// <summary>Discloses ignored standard clip identities and channel counts without claiming their playback was exported.</summary>
    /// <param name="source">The unchanged document retaining its original skeletal clips.</param>
    /// <param name="token">Cancellation checked for each source clip.</param>
    /// <returns>Ordered clip summaries with original indices, labels, durations and channel counts.</returns>
    private static JsonArray IgnoredClips(LegacyModelDocument source, CancellationToken token)
    {
        var rows = new JsonArray();
        for (var index = 0; index < source.SkeletalAnimations.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var clip = source.SkeletalAnimations[index];
            rows.Add(new JsonObject
            {
                ["sourceClip"] = index,
                ["name"] = clip.Name,
                ["duration"] = Float(clip.Duration),
                ["standardTrackCount"] = clip.Tracks.Count,
                ["matrixTrackCount"] = clip.MatrixTracks.Count,
                ["transformBasisCount"] = clip.TransformBases.Count
            });
        }
        return rows;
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
            result.Add((JsonNode?)JsonValue.Create(value));
        }
        return result;
    }

    /// <summary>Retains the original sixteen row-vector matrix components without decomposition.</summary>
    /// <param name="value">An original local transform.</param>
    /// <param name="exactBits">Whether each component must retain its exact float representation.</param>
    /// <returns>The owned source matrix for projection provenance.</returns>
    private static JsonArray Matrix(Matrix4x4 value, bool exactBits = false) => Floats(
        [value.M11, value.M12, value.M13, value.M14, value.M21, value.M22, value.M23, value.M24,
         value.M31, value.M32, value.M33, value.M34, value.M41, value.M42, value.M43, value.M44], exactBits);

    /// <summary>Creates owned component metadata without rejecting ignored nonfinite values.</summary>
    /// <param name="values">The source components in their original order.</param>
    /// <param name="exactBits">Whether every component uses its exact float-bit representation.</param>
    /// <returns>Owned component values, with nonfinite values always represented by exact bits.</returns>
    private static JsonArray Floats(float[] values, bool exactBits = false)
    {
        var result = new JsonArray();
        foreach (var value in values) result.Add(Float(value, exactBits));
        return result;
    }

    /// <summary>Retains ordinary numbers or the exact bits of ignored nonfinite source values.</summary>
    /// <param name="value">The original component or duration.</param>
    /// <param name="exactBits">Whether to record bits even when the value is finite.</param>
    /// <returns>An owned numeric value or object containing its eight-digit float-bit representation.</returns>
    private static JsonNode Float(float value, bool exactBits = false) => exactBits || !float.IsFinite(value)
        ? new JsonObject { ["float32Bits"] = BitConverter.SingleToUInt32Bits(value).ToString("X8", CultureInfo.InvariantCulture) }
        : JsonValue.Create(value);
}
