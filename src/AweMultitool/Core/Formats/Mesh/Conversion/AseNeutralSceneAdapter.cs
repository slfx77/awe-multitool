using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Snapshots the supported ASE output after native conversion, welding and companion resolution.</summary>
internal static class AseNeutralSceneAdapter
{
    /// <summary>Copies an eligible document or reports the native capability that requires its existing writer.</summary>
    internal static bool TryAdapt(ModelDocument document, [NotNullWhen(true)] out SceneDocument? scene,
        out string? unsupportedReason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        cancellationToken.ThrowIfCancellationRequested();
        scene = null;
        unsupportedReason = UnsupportedReason(document, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (unsupportedReason is not null) return false;

        var images = Images(document, cancellationToken);
        var samplers = new List<SceneSampler>();
        var materials = new List<SceneMaterial>();
        foreach (var material in document.Materials)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SceneTextureBinding? binding = null;
            if (material.TextureIndex is { } image && (uint)image < (uint)images.Length)
            {
                var wrap = material.RepeatTexture ? SceneTextureWrap.Repeat : SceneTextureWrap.ClampToEdge;
                binding = new SceneTextureBinding(image, samplers.Count);
                samplers.Add(new SceneSampler(wrap, wrap));
            }
            materials.Add(new SceneMaterial(material.Name, material.BaseColor, binding, Alpha(material.AlphaMode),
                material.AlphaCutoff, material.DoubleSided, material.Unlit));
        }

        var fallbackIndex = materials.Count;
        if (document.Meshes.SelectMany(static mesh => mesh.Primitives)
            .Any(primitive => (uint)primitive.MaterialIndex >= (uint)materials.Count))
            materials.Add(new SceneMaterial("default", Vector4.One, doubleSided: true));
        var meshes = new List<SceneMesh>(document.Meshes.Count);
        foreach (var mesh in document.Meshes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var primitives = new List<ScenePrimitive>(mesh.Primitives.Count);
            foreach (var primitive in mesh.Primitives)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var vertices = Vertices(primitive, cancellationToken);
                var targets = Targets(primitive, cancellationToken);
                var material = (uint)primitive.MaterialIndex < (uint)document.Materials.Count
                    ? primitive.MaterialIndex : fallbackIndex;
                primitives.Add(new ScenePrimitive(primitive.Name, vertices, primitive.Indices, material,
                    SceneColorEncoding.UnsignedByteNormalized, targets));
            }
            meshes.Add(new SceneMesh(mesh.Name, primitives, PoseTiming(mesh, document.Animation)));
        }

        var nodes = document.Nodes.Select(static node =>
            new SceneNode(node.Name, node.Transform, node.ChildNodeIndices, node.MeshIndex)).ToArray();
        var scenes = Scenes(document);
        var tracks = MorphTracks(document, out var durationSeconds, cancellationToken);
        scene = new SceneDocument("ASE", document.Name, scenes, nodes, meshes, materials, images, samplers,
            tracks.Count > 0 ? [new SceneAnimation(document.Animation?.Name ?? "idle", tracks,
                durationSeconds: durationSeconds)] : [],
            sourceIdentity: document.SourceIdentity);
        SceneValidation.Validate(scene, cancellationToken);
        return true;
    }

    /// <summary>Identifies unsupported semantics before any source arrays are copied or discarded.</summary>
    private static string? UnsupportedReason(ModelDocument document, CancellationToken cancellationToken)
    {
        if (document.SourceKind != ModelSourceKind.Ase) return "The document was not produced by the ASE builder.";
        if (document.Skins.Count > 0 || document.SkeletalAnimations.Count > 0)
            return "Skins and skeletal/native matrix animation retain the native writer.";
        if (document.Nodes.Any(static node => node.SkinIndex.HasValue || node.LocalTrs.HasValue ||
                node.Billboard.HasValue || node.Sky || node.Flipbook is not null))
            return "Native node deformation, billboard, sky or flipbook behavior is not in the ASE pilot.";
        if (document.Materials.Any(static material => material.AlphaMode == ModelAlphaMode.Add))
            return "Additive viewer/interchange policy retains the native material writer.";
        if (document.Textures.Any(static texture => texture.PngBytes.Length == 0))
            return "An unresolved encoded image retains the native texture fallback.";
        if (document.Meshes.Count == 0) return "An empty ASE document retains the native empty-result behavior.";
        foreach (var mesh in document.Meshes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (mesh.Primitives.Count == 0 || mesh.Primitives.Any(static primitive => primitive.Indices.Length == 0))
                return "Empty primitives retain the native empty-result behavior.";
            if (mesh.Primitives.Any(static primitive => primitive.VertexSkin is not null))
                return "Per-vertex skin bindings retain the native writer.";
            var targets = mesh.Primitives[0].MorphTargets.Count;
            if (mesh.Primitives.Any(primitive => primitive.MorphTargets.Count != targets))
                return "Mixed per-primitive morph domains require the native writer.";
            if (targets == 0) continue;
            var times = mesh.FrameTimes ?? document.Animation?.FrameTimes;
            if (times is null || times.Count != targets + 1)
                return "Morph targets require exact explicit ASE pose times; the pilot does not infer a frame rate.";
            for (var index = 0; index < times.Count; index++)
                if (!float.IsFinite(times[index]) || times[index] < 0 || (index > 0 && times[index] < times[index - 1]))
                    return "Descending or non-finite pose times cannot be represented by the neutral morph contract.";
        }
        cancellationToken.ThrowIfCancellationRequested();
        return null;
    }

    /// <summary>Retains scene roots, deriving only topological roots when a caller omitted scene definitions.</summary>
    private static SceneDefinition[] Scenes(ModelDocument document)
    {
        if (document.Scenes.Count > 0)
            return document.Scenes.Select(static scene => new SceneDefinition(scene.Name, scene.RootNodeIndices)).ToArray();
        var children = document.Nodes.SelectMany(static node => node.ChildNodeIndices).ToHashSet();
        return [new SceneDefinition(document.Name, Enumerable.Range(0, document.Nodes.Count).Where(index => !children.Contains(index)))];
    }

    /// <summary>Copies each encoded image under cancellation without retaining native decoder buffers.</summary>
    private static SceneImage[] Images(ModelDocument document, CancellationToken cancellationToken)
    {
        var images = new SceneImage[document.Textures.Count];
        for (var index = 0; index < images.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var texture = document.Textures[index];
            images[index] = new SceneImage(texture.Name, texture.PngBytes, SceneJson.Serialize(new JsonObject
            {
                ["aweSourceImage"] = new JsonObject
                {
                    ["chunkId"] = texture.SourceChunkId,
                    ["width"] = texture.Width,
                    ["height"] = texture.Height,
                    ["hasTransparency"] = texture.HasTransparency,
                    ["hasSoftAlpha"] = texture.HasSoftAlpha
                }
            }));
        }
        return images;
    }

    /// <summary>Copies original vertex order and observes cancellation during large source enumerations.</summary>
    private static IEnumerable<SceneVertex> Vertices(ModelPrimitive primitive, CancellationToken cancellationToken)
    {
        for (var index = 0; index < primitive.Vertices.Length; index++)
        {
            if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var vertex = primitive.Vertices[index];
            yield return new SceneVertex(vertex.Position, vertex.Normal, vertex.Color, vertex.TexCoord);
        }
    }

    /// <summary>Copies each complete pose delta domain without dropping or resampling targets.</summary>
    private static IEnumerable<SceneMorphTarget> Targets(ModelPrimitive primitive, CancellationToken cancellationToken)
    {
        for (var target = 0; target < primitive.MorphTargets.Count; target++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new SceneMorphTarget("pose_" + (target + 1), Deltas(primitive.MorphTargets[target], cancellationToken));
        }
    }

    /// <summary>Allows cancellation while the neutral contract snapshots a large pose buffer.</summary>
    private static IEnumerable<Vector3> Deltas(Vector3[] deltas, CancellationToken cancellationToken)
    {
        for (var index = 0; index < deltas.Length; index++)
        {
            if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            yield return deltas[index];
        }
    }

    /// <summary>Creates exact-node morph channels and the existing ASE writer's zero-origin playback envelope.</summary>
    /// <param name="document">Validated ASE output whose animated meshes carry explicit pose times.</param>
    /// <param name="durationSeconds">The latest final source pose time among instantiated animated meshes, or zero without channels.</param>
    /// <param name="cancellationToken">Cancellation checked while copying each source pose and weight key.</param>
    /// <returns>Independent mesh-instance channels preserving absolute times, last-coincident-pose selection and linear weights.</returns>
    /// <remarks>The ASE writer starts playback at zero and ends at its last emitted pose key. Mesh-local times
    /// take precedence over the document fallback; neither the first key nor the scene's frame range shifts
    /// this interval. Channels hold their endpoint pose outside their own key domain.</remarks>
    private static List<SceneMorphTrack> MorphTracks(ModelDocument document, out float durationSeconds,
        CancellationToken cancellationToken)
    {
        var tracks = new List<SceneMorphTrack>();
        durationSeconds = 0;
        for (var node = 0; node < document.Nodes.Count; node++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (document.Nodes[node].MeshIndex is not { } meshIndex || (uint)meshIndex >= (uint)document.Meshes.Count)
                continue;
            var mesh = document.Meshes[meshIndex];
            var targets = mesh.Primitives[0].MorphTargets.Count;
            if (targets == 0) continue;
            var times = mesh.FrameTimes ?? document.Animation!.FrameTimes;
            durationSeconds = Math.Max(durationSeconds, times[^1]);
            // The native ASE writer selects the last source pose at coincident times. Retain
            // every target and source time in mesh metadata, but encode each key time only once.
            var lastPoseByTime = new Dictionary<float, int>();
            for (var pose = 0; pose < times.Count; pose++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                lastPoseByTime[times[pose]] = pose;
            }
            var keys = lastPoseByTime.OrderBy(static entry => entry.Key).ToArray();
            var weights = new float[checked(keys.Length * targets)];
            for (var key = 0; key < keys.Length; key++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (keys[key].Value > 0) weights[key * targets + keys[key].Value - 1] = 1;
            }
            tracks.Add(new SceneMorphTrack(node, targets, keys.Select(static entry => entry.Key), weights));
        }
        return tracks;
    }

    /// <summary>Retains the complete native pose-time domain and its coincident-key playback rule.</summary>
    private static string? PoseTiming(ModelMesh mesh, ModelMorphAnimation? animation)
    {
        if (mesh.Primitives[0].MorphTargets.Count == 0) return null;
        var times = mesh.FrameTimes ?? animation!.FrameTimes;
        var sourceTimes = new JsonArray();
        foreach (var time in times) sourceTimes.Add((JsonNode)time);
        return SceneJson.Serialize(new JsonObject
        {
            ["aweAsePoseTiming"] = new JsonObject
            {
                ["version"] = 1,
                ["sourcePoseTimes"] = sourceTimes,
                ["coincidentKeyPolicy"] = "last-authored-pose"
            }
        });
    }

    /// <summary>Maps only standard alpha policies; additive data never reaches this conversion.</summary>
    private static SceneAlphaMode Alpha(ModelAlphaMode mode) => mode switch
    {
        ModelAlphaMode.Opaque => SceneAlphaMode.Opaque,
        ModelAlphaMode.Mask => SceneAlphaMode.Mask,
        ModelAlphaMode.Blend => SceneAlphaMode.Blend,
        _ => throw new InvalidDataException("Unsupported ASE portable alpha mode.")
    };
}
