using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.BinaryIO;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Memory;
using SharpGLTF.Scenes;
using SharpGLTF.Schema2;
using AlphaMode = SharpGLTF.Materials.AlphaMode;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

using GltfVertex = VertexBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty>;
using GltfMesh = MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty>;
using SkinnedGltfVertex = VertexBuilder<VertexPositionNormal, VertexColor1Texture1, VertexJoints4>;
using SkinnedGltfMesh = MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexJoints4>;

/// <summary>
/// Builds a glTF 2.0 binary (GLB) from a <see cref="ModelDocument"/>.
/// </summary>
public static class GltfModelExporter
{
    /// <summary>
    /// Builds a GLB in memory for this tool's own viewer. Returns <c>(null, 0)</c> when the
    /// document has no geometry.
    /// </summary>
    /// <remarks>
    /// Additive effects keep their original art and carry a <c>blend: "add"</c> tag, because the
    /// viewer reproduces the engine's blending exactly. The on-disk export bakes instead — see
    /// <see cref="Save"/>.
    /// </remarks>
    public static (byte[]? GlbBytes, int Triangles) BuildGlbBytes(ModelDocument document)
    {
        var (model, triangles) = BuildModel(document, bakeAdditiveAlpha: false);
        if (model is null)
        {
            return (null, 0);
        }

        using var buffer = new MemoryStream();
        model.WriteGLB(buffer);
        return (buffer.ToArray(), triangles);
    }

    /// <summary>
    /// Writes a GLB to disk. The output directory is only created once the model is valid.
    /// </summary>
    /// <remarks>
    /// A file has to stand on its own in Blender or a web viewer, none of which know this tool's
    /// tags, so additive effects have their transparency baked into the image here.
    /// </remarks>
    public static (string? OutputPath, int Triangles) Save(ModelDocument document, string outputDirectory, string stem)
    {
        var (model, triangles) = BuildModel(document, bakeAdditiveAlpha: true);
        if (model is null)
        {
            return (null, 0);
        }

        Directory.CreateDirectory(outputDirectory);
        var outputPath = Path.Combine(outputDirectory, stem + ".glb");
        model.SaveGLB(outputPath);
        return (outputPath, triangles);
    }

    private static (ModelRoot? Model, int Triangles) BuildModel(
        ModelDocument document, bool bakeAdditiveAlpha)
    {
        ArgumentNullException.ThrowIfNull(document);

        var bakedAlpha = bakeAdditiveAlpha ? new Dictionary<int, byte[]>() : null;
        var scene = new SceneBuilder();
        var materials = document.Materials
            .Select(m => BuildMaterial(m, document.Textures, bakedAlpha))
            .ToArray();

        // A skinned document cannot be flattened — its skeleton has to survive as a node tree — so it
        // takes an entirely separate path. Everything below is the rigid, flattening path unchanged.
        if (document.Skins.Count > 0)
        {
            return BuildSkinnedModel(document, scene, materials);
        }

        var totalTriangles = 0;

        var roots = document.Scenes.Count > 0
            ? document.Scenes.SelectMany(static s => s.RootNodeIndices).ToArray()
            : [.. Enumerable.Range(0, document.Nodes.Count)];

        var visited = new HashSet<int>();
        var meshCache = new Dictionary<int, GltfMesh?>();
        foreach (var rootIndex in roots)
        {
            totalTriangles += AddNodeRecursive(
                scene, document, materials, rootIndex, Matrix4x4.Identity, visited, meshCache);
        }

        if (totalTriangles == 0)
        {
            return (null, 0);
        }

        var model = scene.ToGltf2();
        AddMorphAnimation(model, document);
        GltfNormalSmoother.SmoothNormals(model);
        return (model, totalTriangles);
    }

    /// <summary>
    /// The skinned path: the node hierarchy is reproduced as a glTF node tree so the skeleton
    /// survives, meshes bind to their skin's joints, and each bone track becomes a node animation.
    /// </summary>
    /// <remarks>
    /// Nothing here touches the rigid path's methods, so a document with no skins never reaches it
    /// and its export is byte-identical to before.
    /// </remarks>
    private static (ModelRoot? Model, int Triangles) BuildSkinnedModel(
        ModelDocument document, SceneBuilder scene, IReadOnlyList<MaterialBuilder> materials)
    {
        var builders = new NodeBuilder?[document.Nodes.Count];
        var visited = new HashSet<int>();
        foreach (var root in SkinnedRoots(document))
        {
            BuildNodeTree(document, root, null, builders, visited);
        }

        var totalTriangles = 0;
        var meshCache = new Dictionary<int, GltfMesh?>();

        for (var i = 0; i < document.Nodes.Count; i++)
        {
            var node = document.Nodes[i];
            if (builders[i] is not { } nb ||
                node.MeshIndex is not { } meshIndex ||
                (uint)meshIndex >= (uint)document.Meshes.Count)
            {
                continue;
            }

            if (node.SkinIndex is { } skinIndex && (uint)skinIndex < (uint)document.Skins.Count)
            {
                totalTriangles += AddSkinnedMesh(
                    document, scene, materials, meshIndex, document.Skins[skinIndex], builders);
            }
            else
            {
                // A rigid mesh inside a skinned document rides its own node, not a joint.
                var (mesh, triangles) = GetOrBuildMesh(document, materials, meshIndex, meshCache);
                if (mesh is not null)
                {
                    scene.AddRigidMesh(mesh, nb);
                    totalTriangles += triangles;
                }
            }
        }

        if (totalTriangles == 0)
        {
            return (null, 0);
        }

        WireSkeletalAnimations(document, builders);

        var model = scene.ToGltf2();
        AddMorphAnimation(model, document);
        GltfNormalSmoother.SmoothNormals(model);
        return (model, totalTriangles);
    }

    /// <summary>The topological roots: scene roots when given, otherwise nodes no node parents.</summary>
    private static IEnumerable<int> SkinnedRoots(ModelDocument document)
    {
        if (document.Scenes.Count > 0)
        {
            return document.Scenes.SelectMany(static s => s.RootNodeIndices).Distinct();
        }

        var children = new HashSet<int>();
        foreach (var node in document.Nodes)
        {
            foreach (var child in node.ChildNodeIndices)
            {
                children.Add(child);
            }
        }

        return Enumerable.Range(0, document.Nodes.Count).Where(index => !children.Contains(index));
    }

    /// <summary>Reproduces one node and its descendants as a <see cref="NodeBuilder"/> subtree.</summary>
    private static void BuildNodeTree(
        ModelDocument document, int index, NodeBuilder? parent, NodeBuilder?[] builders, HashSet<int> visited)
    {
        if ((uint)index >= (uint)document.Nodes.Count || !visited.Add(index))
        {
            return;
        }

        var node = document.Nodes[index];
        var nb = parent is null ? new NodeBuilder(node.Name) : parent.CreateNode(node.Name);
        if (node.LocalTrs is { } trs)
        {
            nb.WithLocalScale(trs.Scale).WithLocalRotation(trs.Rotation).WithLocalTranslation(trs.Translation);
        }
        else
        {
            nb.LocalMatrix = node.Transform;
        }

        builders[index] = nb;
        foreach (var child in node.ChildNodeIndices)
        {
            BuildNodeTree(document, child, nb, builders, visited);
        }
    }

    /// <summary>Builds a skinned mesh and binds it to its skin's joints, with the IR's bind matrices.</summary>
    private static int AddSkinnedMesh(
        ModelDocument document, SceneBuilder scene, IReadOnlyList<MaterialBuilder> materials,
        int meshIndex, ModelSkin skin, NodeBuilder?[] builders)
    {
        var bindings = new (NodeBuilder Joint, Matrix4x4 InverseBindMatrix)[skin.JointNodeIndices.Length];
        for (var j = 0; j < bindings.Length; j++)
        {
            var nodeIndex = skin.JointNodeIndices[j];
            if ((uint)nodeIndex >= (uint)builders.Length || builders[nodeIndex] is not { } joint)
            {
                return 0;   // a skin whose joints were never built cannot be posed
            }

            bindings[j] = (joint, skin.InverseBindMatrices[j]);
        }

        var modelMesh = document.Meshes[meshIndex];
        var mesh = new SkinnedGltfMesh(modelMesh.Name);
        var triangles = 0;
        foreach (var primitive in modelMesh.Primitives)
        {
            var builder = mesh.UsePrimitive(ResolveMaterial(primitive, materials));
            triangles += AddSkinnedTriangles(builder, primitive, bindings.Length);
        }

        if (triangles == 0)
        {
            return 0;
        }

        scene.AddSkinnedMesh(mesh, bindings);
        return triangles;
    }

    private static int AddSkinnedTriangles(
        PrimitiveBuilder<MaterialBuilder, VertexPositionNormal, VertexColor1Texture1, VertexJoints4> builder,
        ModelPrimitive primitive, int jointCount)
    {
        if (primitive.Indices.Length % 3 != 0)
        {
            throw new InvalidDataException(
                $"Mesh primitive '{primitive.Name}' has {primitive.Indices.Length} indices; " +
                "triangle indices must come in complete triples.");
        }

        var triangles = 0;
        for (var i = 0; i + 2 < primitive.Indices.Length; i += 3)
        {
            var ia = primitive.Indices[i];
            var ib = primitive.Indices[i + 1];
            var ic = primitive.Indices[i + 2];

            if ((uint)ia >= (uint)primitive.Vertices.Length ||
                (uint)ib >= (uint)primitive.Vertices.Length ||
                (uint)ic >= (uint)primitive.Vertices.Length)
            {
                continue;
            }

            builder.AddTriangle(
                MakeSkinnedVertex(primitive, ia, jointCount),
                MakeSkinnedVertex(primitive, ib, jointCount),
                MakeSkinnedVertex(primitive, ic, jointCount));
            triangles++;
        }

        return triangles;
    }

    private static SkinnedGltfVertex MakeSkinnedVertex(ModelPrimitive primitive, int index, int jointCount)
    {
        var vertex = primitive.Vertices[index];
        var geometry = new VertexPositionNormal(vertex.Position, vertex.Normal);
        var material = new VertexColor1Texture1(vertex.Color, vertex.TexCoord);
        var skin = primitive.VertexSkin is { } bindings && index < bindings.Count
            ? MakeJoints(bindings[index], jointCount)
            : new VertexJoints4(0);
        return new SkinnedGltfVertex(geometry, material, skin);
    }

    private static VertexJoints4 MakeJoints(ModelVertexSkin binding, int jointCount)
    {
        Span<float> indices = [binding.Joints.X, binding.Joints.Y, binding.Joints.Z, binding.Joints.W];
        Span<float> weights = [binding.Weights.X, binding.Weights.Y, binding.Weights.Z, binding.Weights.W];

        var pairs = new (int, float)[4];
        for (var k = 0; k < 4; k++)
        {
            var joint = (int)indices[k];
            pairs[k] = ((uint)joint < (uint)jointCount ? joint : 0, weights[k]);
        }

        return new VertexJoints4(pairs);
    }

    private static void WireSkeletalAnimations(ModelDocument document, NodeBuilder?[] builders)
    {
        foreach (var clip in document.SkeletalAnimations)
        {
            foreach (var track in clip.Tracks)
            {
                if ((uint)track.NodeIndex >= (uint)builders.Length || builders[track.NodeIndex] is not { } joint)
                {
                    continue;
                }

                var times = track.Times;
                if (track.Translations is { } translations)
                {
                    var curve = joint.UseTranslation(clip.Name);
                    for (var k = 0; k < times.Count && k < translations.Count; k++)
                    {
                        curve.SetPoint(times[k], translations[k]);
                    }
                }

                if (track.Rotations is { } rotations)
                {
                    var curve = joint.UseRotation(clip.Name);
                    for (var k = 0; k < times.Count && k < rotations.Count; k++)
                    {
                        curve.SetPoint(times[k], rotations[k]);
                    }
                }

                if (track.Scales is { } scales)
                {
                    var curve = joint.UseScale(clip.Name);
                    for (var k = 0; k < times.Count && k < scales.Count; k++)
                    {
                        curve.SetPoint(times[k], scales[k]);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Walks the node tree, accumulating world transforms. The IR hierarchy is flattened: each
    /// mesh-bearing node is added to the scene with its composed world matrix rather than being
    /// reproduced as a glTF node tree.
    /// </summary>
    private static int AddNodeRecursive(
        SceneBuilder scene, ModelDocument document, IReadOnlyList<MaterialBuilder> materials,
        int nodeIndex, Matrix4x4 parentTransform, HashSet<int> visited,
        Dictionary<int, GltfMesh?> meshCache, bool sky = false)
    {
        if ((uint)nodeIndex >= (uint)document.Nodes.Count || !visited.Add(nodeIndex))
        {
            return 0;
        }

        var node = document.Nodes[nodeIndex];
        var worldTransform = node.Transform * parentTransform;
        var totalTriangles = 0;
        // The tree is flattened at export, so an inherited flag has to ride down to the
        // mesh-bearing nodes that survive.
        sky |= node.Sky;

        if (node.MeshIndex is { } meshIndex && (uint)meshIndex < (uint)document.Meshes.Count)
        {
            var (mesh, triangles) = GetOrBuildMesh(document, materials, meshIndex, meshCache);
            if (mesh is not null)
            {
                // Instances are placed through a NodeBuilder rather than a bare matrix because only
                // the node carries a writable name and extras.
                var instanceNode = new NodeBuilder(node.Name) { LocalMatrix = worldTransform };
                if (BuildExtras(node, sky) is { } extras)
                {
                    instanceNode.Extras = extras;
                }

                scene.AddRigidMesh(mesh, instanceNode);
                totalTriangles += triangles;
            }
        }

        foreach (var childIndex in node.ChildNodeIndices)
        {
            totalTriangles += AddNodeRecursive(
                scene, document, materials, childIndex, worldTransform, visited, meshCache, sky);
        }

        return totalTriangles;
    }

    /// <summary>
    /// The node's runtime intent as glTF <c>extras</c>, or <see langword="null"/> when it has none.
    /// </summary>
    /// <remarks>
    /// glTF cannot express "face the camera", "surround the camera" or "cycle these frames", so the
    /// intent rides along as node extras and arrives in three.js as <c>userData</c>. A flipbook
    /// frame travels as one compact string, <c>"group:frame:count:periodMs"</c> — the viewer
    /// reassembles the groups; any other importer sees a stack of quads.
    /// </remarks>
    private static JsonObject? BuildExtras(ModelNode node, bool sky)
    {
        if (node.Billboard is null && !sky && node.Flipbook is null)
        {
            return null;
        }

        var extras = new JsonObject();
        if (node.Billboard is { } kind)
        {
            extras["billboard"] = kind == ModelBillboard.Axial ? "axial" : "spherical";
        }

        if (sky)
        {
            extras["sky"] = true;
        }

        if (node.Flipbook is { } flipbook)
        {
            extras["flipbook"] = string.Create(
                CultureInfo.InvariantCulture,
                $"{flipbook.Group}:{flipbook.Frame}:{flipbook.Count}:{flipbook.PeriodMs}");
        }

        return extras;
    }

    /// <summary>
    /// Builds each mesh once and reuses the builder for every node that references it.
    /// </summary>
    /// <remarks>
    /// SharpGLTF keys instancing on the mesh builder instance, so reusing one emits a single glTF
    /// mesh with several nodes pointing at it. Rebuilding per node would duplicate the geometry —
    /// which matters as soon as a level places hundreds of copies of the same sprite quad.
    /// </remarks>
    private static (GltfMesh? Mesh, int Triangles) GetOrBuildMesh(
        ModelDocument document, IReadOnlyList<MaterialBuilder> materials,
        int meshIndex, Dictionary<int, GltfMesh?> cache)
    {
        if (cache.TryGetValue(meshIndex, out var cached))
        {
            return (cached, cached is null ? 0 : CountTriangles(document.Meshes[meshIndex]));
        }

        var modelMesh = document.Meshes[meshIndex];
        var mesh = new GltfMesh(modelMesh.Name);
        var totalTriangles = 0;

        foreach (var primitive in modelMesh.Primitives)
        {
            var builder = mesh.UsePrimitive(ResolveMaterial(primitive, materials));
            totalTriangles += AddTriangles(builder, primitive);
            AddMorphTargets(mesh, primitive);
        }

        var result = totalTriangles == 0 ? null : mesh;
        cache[meshIndex] = result;
        return (result, totalTriangles);
    }

    /// <summary>
    /// Adds a primitive's animation poses as glTF morph targets.
    /// </summary>
    /// <remarks>
    /// SharpGLTF keys a target's deltas by the rest-pose vertex rather than by index, so every
    /// duplicated corner sharing a position moves together. That is what the source intends —
    /// duplicated corners all came from one Max vertex — with the single caveat that two distinct
    /// vertices sitting at exactly the same rest position would be welded for animation purposes.
    /// </remarks>
    private static void AddMorphTargets(GltfMesh mesh, ModelPrimitive primitive)
    {
        for (var target = 0; target < primitive.MorphTargets.Count; target++)
        {
            var deltas = primitive.MorphTargets[target];
            var builder = mesh.UseMorphTarget(target);


            for (var v = 0; v < primitive.Vertices.Length && v < deltas.Length; v++)
            {
                // Vertex 0 is always written, even when it does not move: a target with no entries
                // at all is dropped on export, which would leave the weight track addressing more
                // targets than the mesh has. A pose identical to the rest pose is legitimate — an
                // animation that returns to where it started has one.
                if (v > 0 && deltas[v].LengthSquared() < 1e-12f)
                {
                    continue;
                }

                var vertex = primitive.Vertices[v];
                builder.SetVertexDelta(
                    new VertexPositionNormal(vertex.Position, vertex.Normal),
                    new VertexGeometryDelta(deltas[v], Vector3.Zero, Vector3.Zero));
            }

        }
    }

    /// <summary>
    /// Drives the morph weights so the poses play back in order, each held for its own keyframe.
    /// </summary>
    /// <remarks>
    /// Applied to the finished model rather than through the scene builder, because only here is the
    /// exported target count knowable — the weight track has to be exactly as wide as the mesh's
    /// morph targets, and a builder-side count can disagree with what conversion produced.
    /// </remarks>
    private static void AddMorphAnimation(ModelRoot model, ModelDocument document)
    {
        // A level carries no document-wide clip — each merged prop brings its own times — so the
        // track is created whenever anything in the scene has morph targets to drive.
        var name = document.Animation?.Name ?? "idle";
        var shared = document.Animation?.FrameTimes;

        // glTF meshes are emitted in document order, so a node's mesh name identifies the source
        // mesh whose times apply.
        var timesByMeshName = document.Meshes
            .Where(static mesh => mesh.FrameTimes is { Count: > 0 })
            .GroupBy(static mesh => mesh.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().FrameTimes!, StringComparer.Ordinal);

        Animation? track = null;

        foreach (var node in model.LogicalNodes)
        {
            var targets = node.Mesh?.Primitives.Max(static p => p.MorphTargetsCount) ?? 0;
            if (targets == 0)
            {
                continue;
            }

            var times = node.Mesh?.Name is { } meshName &&
                timesByMeshName.TryGetValue(meshName, out var own)
                    ? own
                    : shared;

            var keyframes = new Dictionary<float, ArraySegment<float>>();
            for (var pose = 0; pose <= targets; pose++)
            {
                var time = times is not null && pose < times.Count ? times[pose] : pose / 30f;

                // Pose 0 is the base mesh, so its keyframe is every weight at zero.
                var weights = new float[targets];
                if (pose > 0)
                {
                    weights[pose - 1] = 1f;
                }

                keyframes[time] = new ArraySegment<float>(weights);
            }

            track ??= model.CreateAnimation(name);
            track.CreateMorphChannel(node, keyframes, targets, linear: true);
        }
    }

    /// <summary>
    /// Triangles a mesh contributes on a repeat instancing, counted the same way
    /// <see cref="AddTriangles"/> does: indices addressing a vertex that does not exist are dropped.
    /// </summary>
    private static int CountTriangles(ModelMesh modelMesh)
    {
        var triangles = 0;
        foreach (var primitive in modelMesh.Primitives)
        {
            for (var i = 0; i + 2 < primitive.Indices.Length; i += 3)
            {
                if (IsInRange(primitive, i) && IsInRange(primitive, i + 1) && IsInRange(primitive, i + 2))
                {
                    triangles++;
                }
            }
        }

        return triangles;

        static bool IsInRange(ModelPrimitive primitive, int i) =>
            (uint)primitive.Indices[i] < (uint)primitive.Vertices.Length;
    }

    private static int AddTriangles(
        PrimitiveBuilder<MaterialBuilder, VertexPositionNormal, VertexColor1Texture1, VertexEmpty> builder,
        ModelPrimitive primitive)
    {
        if (primitive.Indices.Length % 3 != 0)
        {
            throw new InvalidDataException(
                $"Mesh primitive '{primitive.Name}' has {primitive.Indices.Length} indices; " +
                "triangle indices must come in complete triples.");
        }

        var triangles = 0;
        for (var i = 0; i + 2 < primitive.Indices.Length; i += 3)
        {
            var ia = primitive.Indices[i];
            var ib = primitive.Indices[i + 1];
            var ic = primitive.Indices[i + 2];

            // Shipped art occasionally contains stale indices, so a single out-of-range value drops
            // its own triangle rather than failing the whole mesh.
            if ((uint)ia >= (uint)primitive.Vertices.Length ||
                (uint)ib >= (uint)primitive.Vertices.Length ||
                (uint)ic >= (uint)primitive.Vertices.Length)
            {
                continue;
            }

            builder.AddTriangle(
                MakeVertex(primitive.Vertices[ia]),
                MakeVertex(primitive.Vertices[ib]),
                MakeVertex(primitive.Vertices[ic]));
            triangles++;
        }

        return triangles;
    }

    private static GltfVertex MakeVertex(ModelVertex vertex) => new(
        new VertexPositionNormal(vertex.Position, vertex.Normal),
        new VertexColor1Texture1(vertex.Color, vertex.TexCoord));

    private static MaterialBuilder ResolveMaterial(ModelPrimitive primitive, IReadOnlyList<MaterialBuilder> materials) =>
        primitive.MaterialIndex >= 0 && primitive.MaterialIndex < materials.Count
            ? materials[primitive.MaterialIndex]
            : DefaultMaterial;

    private static readonly MaterialBuilder DefaultMaterial =
        new MaterialBuilder("default").WithUnlitShader().WithDoubleSide(true);

    private static MaterialBuilder BuildMaterial(
        RenderMaterial material,
        List<ModelTexture> textures,
        Dictionary<int, byte[]>? bakedAlpha)
    {
        var builder = new MaterialBuilder(material.Name)
            .WithBaseColor(material.BaseColor)
            .WithDoubleSide(material.DoubleSided);

        if (material.Unlit)
        {
            builder.WithUnlitShader();
        }
        else
        {
            // glTF defaults metallicFactor to 1.0, which renders these fixed-function surfaces as
            // rough metal — glossy in ways the original engine never was.
            builder.WithMetallicRoughness(0f, 1f);
        }

        // Baking replaces the image, so it has to happen before the channel is set.
        var baking = bakedAlpha is not null && material.AlphaMode == ModelAlphaMode.Add;

        if (material.TextureIndex is { } textureIndex &&
            (uint)textureIndex < (uint)textures.Count &&
            textures[textureIndex].PngBytes is { Length: > 0 } pngBytes)
        {
            if (baking)
            {
                // Cached per texture: one effect's art is shared by every instance of its class.
                if (!bakedAlpha!.TryGetValue(textureIndex, out var baked))
                {
                    baked = ImageWriter.BakeBrightnessIntoAlpha(pngBytes);
                    bakedAlpha[textureIndex] = baked;
                }

                pngBytes = baked;
            }

            builder.WithChannelImage(KnownChannel.BaseColor, new MemoryImage(pngBytes));

            // The sampler is set through a re-fetched channel handle, after the image.
            var wrap = material.RepeatTexture ? TextureWrapMode.REPEAT : TextureWrapMode.CLAMP_TO_EDGE;
            builder.GetChannel(KnownChannel.BaseColor)!.Texture.WithSampler(wrap, wrap);
        }

        switch (material.AlphaMode)
        {
            case ModelAlphaMode.Mask:
                builder.WithAlpha(AlphaMode.MASK, material.AlphaCutoff);
                break;
            case ModelAlphaMode.Blend:
                builder.WithAlpha(AlphaMode.BLEND);
                break;
            case ModelAlphaMode.Add:
                builder.WithAlpha(AlphaMode.BLEND);

                // Two ways to say the same thing, for two audiences. In the file the transparency
                // is baked into the image, so any glTF viewer shows a translucent effect. In
                // memory the image is untouched and the tag tells this tool's viewer to blend
                // additively, which is what the game does.
                if (!baking)
                {
                    builder.Extras = new JsonObject { ["blend"] = "add" };
                }

                break;
            default:
                break; // OPAQUE is the implicit default and must not be set explicitly.
        }

        return builder;
    }
}
