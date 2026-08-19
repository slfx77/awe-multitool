using System.Numerics;
using System.Text.Json.Nodes;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Memory;
using SharpGLTF.Scenes;
using SharpGLTF.Schema2;
using AlphaMode = SharpGLTF.Materials.AlphaMode;

namespace JimmyPCTool.Core.Formats.Mesh.Conversion;

using GltfVertex = VertexBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty>;
using GltfMesh = MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty>;

/// <summary>
/// Builds a glTF 2.0 binary (GLB) from a <see cref="ModelDocument"/>.
/// </summary>
public static class GltfModelExporter
{
    /// <summary>Builds a GLB in memory. Returns <c>(null, 0)</c> when the document has no geometry.</summary>
    public static (byte[]? GlbBytes, int Triangles) BuildGlbBytes(ModelDocument document)
    {
        var (model, triangles) = BuildModel(document);
        if (model is null)
        {
            return (null, 0);
        }

        using var buffer = new MemoryStream();
        model.WriteGLB(buffer);
        return (buffer.ToArray(), triangles);
    }

    /// <summary>Writes a GLB to disk. The output directory is only created once the model is valid.</summary>
    public static (string? OutputPath, int Triangles) Save(ModelDocument document, string outputDirectory, string stem)
    {
        var (model, triangles) = BuildModel(document);
        if (model is null)
        {
            return (null, 0);
        }

        Directory.CreateDirectory(outputDirectory);
        var outputPath = Path.Combine(outputDirectory, stem + ".glb");
        model.SaveGLB(outputPath);
        return (outputPath, triangles);
    }

    private static (ModelRoot? Model, int Triangles) BuildModel(ModelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var scene = new SceneBuilder();
        var materials = document.Materials.Select(m => BuildMaterial(m, document.Textures)).ToArray();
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
        AddMorphAnimation(model, document.Animation);
        GltfNormalSmoother.SmoothNormals(model);
        return (model, totalTriangles);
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
                if (node.Billboard is not null || sky)
                {
                    // glTF cannot express "face the camera" or "surround the camera", so the intent
                    // rides along as node extras and arrives in three.js as userData. Static
                    // importers simply ignore it.
                    var extras = new JsonObject();
                    if (node.Billboard is { } kind)
                    {
                        extras["billboard"] = kind == ModelBillboard.Axial ? "axial" : "spherical";
                    }

                    if (sky)
                    {
                        extras["sky"] = true;
                    }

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
    private static void AddMorphAnimation(ModelRoot model, ModelMorphAnimation? animation)
    {
        if (animation is null)
        {
            return;
        }

        Animation? track = null;

        foreach (var node in model.LogicalNodes)
        {
            var targets = node.Mesh?.Primitives.Max(static p => p.MorphTargetsCount) ?? 0;
            if (targets == 0)
            {
                continue;
            }

            var keyframes = new Dictionary<float, ArraySegment<float>>();
            for (var pose = 0; pose <= targets; pose++)
            {
                var time = pose < animation.FrameTimes.Count ? animation.FrameTimes[pose] : pose / 30f;

                // Pose 0 is the base mesh, so its keyframe is every weight at zero.
                var weights = new float[targets];
                if (pose > 0)
                {
                    weights[pose - 1] = 1f;
                }

                keyframes[time] = new ArraySegment<float>(weights);
            }

            track ??= model.CreateAnimation(animation.Name);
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

    private static MaterialBuilder BuildMaterial(RenderMaterial material, List<ModelTexture> textures)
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

        if (material.TextureIndex is { } textureIndex &&
            (uint)textureIndex < (uint)textures.Count &&
            textures[textureIndex].PngBytes is { Length: > 0 } pngBytes)
        {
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
            default:
                break; // OPAQUE is the implicit default and must not be set explicitly.
        }

        return builder;
    }
}
