using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Omt;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>
///     Turns the geometry inside an OMT container into a <see cref="ModelDocument" />.
/// </summary>
/// <remarks>
///     A level is just every <c>3DSh</c> chunk in its container: the shapes are already stored in level
///     world coordinates, so assembling one is a merge rather than a placement problem. Materials and
///     textures are shared across shapes, so both are cached by chunk id.
/// </remarks>
public static class OmSceneBuilder
{
    /// <summary>Builds a document containing every shape in the container.</summary>
    /// <param name="omt">The borrowed complete OMT container.</param>
    /// <param name="name">The scene's display name.</param>
    /// <param name="includeCollision">
    ///     Include polygons with no material. The engine skips these — a null material means "not drawn" —
    ///     and in this game they are the <c>BLOCKING_*</c> collision volumes, which enclose the level and
    ///     would hide it if rendered.
    /// </param>
    /// <param name="sourceIdentity">The caller's exact container identity, independent of the display name.</param>
    /// <returns>The converted scene with its explicit OMT producer and source identity.</returns>
    public static ModelDocument BuildScene(ReadOnlySpan<byte> omt, string name, bool includeCollision = false,
        string? sourceIdentity = null)
    {
        var entries = OmtFile.GetFileList(omt);
        return Build(omt, entries, entries.Where(e => e.Directory == OmtFile.ShapeType), name, includeCollision,
            sourceIdentity);
    }

    /// <summary>Builds a document containing a single named shape.</summary>
    /// <param name="omt">The borrowed complete OMT container, including companions.</param>
    /// <param name="shapeEntry">The exact shape occurrence selected from this container.</param>
    /// <param name="name">The document's display name.</param>
    /// <param name="includeCollision">Whether unresolved-material polygons are included explicitly.</param>
    /// <param name="sourceIdentity">The caller's container and shape-occurrence identity.</param>
    /// <returns>The selected shape with the same material and coordinate policy as whole-scene conversion.</returns>
    public static ModelDocument BuildShape(
        ReadOnlySpan<byte> omt, ArchiveEntry shapeEntry, string name, bool includeCollision = false,
        string? sourceIdentity = null)
    {
        ArgumentNullException.ThrowIfNull(shapeEntry);
        return Build(omt, OmtFile.GetFileList(omt), [shapeEntry], name, includeCollision, sourceIdentity);
    }

    /// <summary>Converts selected occurrences while sharing only container-local material and texture identities.</summary>
    private static ModelDocument Build(
        ReadOnlySpan<byte> omt,
        IReadOnlyList<ArchiveEntry> entries,
        IEnumerable<ArchiveEntry> shapeEntries,
        string name,
        bool includeCollision,
        string? sourceIdentity)
    {
        var document = new ModelDocument { Name = name, SourceKind = ModelSourceKind.Omt, SourceIdentity = sourceIdentity };
        var scene = new ModelScene { Name = name };
        document.Scenes.Add(scene);

        var materialEntries = entries
            .Where(e => e.Directory == OmtFile.MaterialType)
            .ToDictionary(e => e.Id);
        var canvasEntries = entries
            .Where(e => e.Directory == OmtFile.CanvasType)
            .ToDictionary(e => e.Id);

        var materialCache = new Dictionary<int, int>();
        var textureCache = new Dictionary<int, int>();

        foreach (var entry in shapeEntries)
        {
            var shape = OmShapeFile.Parse(omt.Slice((int)entry.Offset, (int)entry.Size), entry.Name);
            var mesh = BuildMesh(
                omt, shape, document, materialEntries, canvasEntries, materialCache, textureCache, includeCollision);
            if (mesh.Primitives.Count == 0)
            {
                continue;
            }

            var meshIndex = document.Meshes.Count;
            document.Meshes.Add(mesh);

            var nodeIndex = document.Nodes.Count;
            document.Nodes.Add(new ModelNode { Name = shape.Name, MeshIndex = meshIndex });
            scene.RootNodeIndices.Add(nodeIndex);
        }

        document.ApplyTextureWrapFromUvBounds();
        document.RecomputeTriangleCount();
        return document;
    }

    private static ModelMesh BuildMesh(
        ReadOnlySpan<byte> omt,
        OmShape shape,
        ModelDocument document,
        Dictionary<int, ArchiveEntry> materialEntries,
        Dictionary<int, ArchiveEntry> canvasEntries,
        Dictionary<int, int> materialCache,
        Dictionary<int, int> textureCache,
        bool includeCollision)
    {
        var mesh = new ModelMesh { Name = shape.Name };

        // One primitive per material: glTF cannot mix materials within a primitive, and grouping
        // here keeps the draw-call count proportional to materials rather than polygons.
        foreach (var group in shape.Polygons.GroupBy(p => p.MaterialChunkId))
        {
            // A null material means the engine does not draw the polygon. Here that marks the
            // BLOCKING_* collision volumes, which enclose the level and would occlude it entirely.
            // A link to a material chunk the container no longer holds is the same layer arrived at
            // differently: the link only binds when the chunk exists, so the polygon keeps a null
            // material and never draws. Levels use the deletion deliberately — level5b's embedded
            // phone booth shape lost its material because the C3DPhoneBooth entity draws instead,
            // and every level's blockcrate/blockworld hulls lost theirs together. Rendering them
            // anyway produces white shells standing in the level.
            var unresolvable = group.Key >= 0 && !materialEntries.ContainsKey(group.Key);
            if ((group.Key < 0 || unresolvable) && !includeCollision)
            {
                continue;
            }

            var materialIndex = ResolveMaterial(
                omt, group.Key, document, materialEntries, canvasEntries, materialCache, textureCache);

            var vertices = new List<ModelVertex>();
            var indices = new List<int>();
            var normalFallbackVertices = new List<int>();

            foreach (var polygon in group)
            {
                AppendPolygon(polygon, shape, vertices, indices, normalFallbackVertices);
            }

            if (indices.Count == 0)
            {
                continue;
            }

            mesh.Primitives.Add(new ModelPrimitive
            {
                Name = $"{shape.Name}_mat{group.Key}",
                MaterialIndex = materialIndex,
                Vertices = [.. vertices],
                Indices = [.. indices],
                ExtrasJson = NormalFallbackMetadata(normalFallbackVertices)
            });
        }

        return mesh;
    }

    /// <summary>
    ///     Emits one polygon as a triangle fan, converting from the engine's coordinate system to glTF's.
    /// </summary>
    /// <remarks>
    ///     Corners are duplicated per polygon because UVs differ between faces sharing a vertex;
    ///     <see cref="Slfx77.Multitool.Media.Models.GltfNormalSmoother" /> repairs the resulting faceted shading later.
    /// </remarks>
    private static void AppendPolygon(
        OmPolygon polygon, OmShape shape, List<ModelVertex> vertices, List<int> indices,
        List<int> normalFallbackVertices)
    {
        if (polygon.Vertices.Length < 3)
        {
            return;
        }

        var baseIndex = vertices.Count;
        foreach (var corner in polygon.Vertices)
        {
            var position = (uint)corner.VertexIndex < (uint)shape.Vertices.Length
                ? shape.Vertices[corner.VertexIndex]
                : Vector3.Zero;

            var normal = (uint)corner.NormalIndex < (uint)shape.Normals.Length
                ? shape.Normals[corner.NormalIndex]
                : polygon.Normal;

            // Some shipped OMT corners author NaN normal components while their polygon
            // still carries a finite direction. Reuse that authored direction, as for a
            // missing normal index; the polygon winding must not be used to invent its sign.
            if (!IsFinite(normal) && IsFinite(polygon.Normal) && polygon.Normal.LengthSquared() >= 1e-12f)
            {
                normal = polygon.Normal;
                normalFallbackVertices.Add(vertices.Count);
            }

            if (normal.LengthSquared() < 1e-12f)
            {
                normal = Vector3.UnitY;
            }

            // The source stores V negated and bottom-up (3ds Max convention), arriving in [-1, 0].
            // glTF is top-down, so the conversion is v = 1 - vMax, and vMax = -vStored, giving
            // v = 1 + vStored. Plain negation would yield the same [0, 1] range but upside down.
            vertices.Add(new ModelVertex(
                ToGltf(position),
                Vector3.Normalize(ToGltf(normal)),
                Vector4.One,
                new Vector2(corner.U, 1f + corner.V)));
        }

        // Mirroring reverses triangle orientation, so wind the fan backwards to keep front faces out.
        // The stored winding is clockwise-front, DirectX's convention. Mirroring Z reverses the
        // orientation once, which alone lands the mirrored polygons counter-clockwise — exactly
        // glTF's front — so the corners are emitted in stored order. Adding a reversal on top
        // faces every polygon backwards, which double-sided drawing used to hide and back-face
        // culling exposes as a level visible only from below.
        for (var i = 1; i + 1 < polygon.Vertices.Length; i++)
        {
            indices.Add(baseIndex);
            indices.Add(baseIndex + i);
            indices.Add(baseIndex + i + 1);
        }
    }

    /// <summary>Records the exact converted corners that used an authored polygon direction instead of a nonfinite corner normal.</summary>
    /// <param name="indices">Vertex indices in one primitive, in emitted order.</param>
    /// <returns>Object-shaped provenance, or null when no corner needed this fallback.</returns>
    private static string? NormalFallbackMetadata(IReadOnlyList<int> indices)
    {
        if (indices.Count == 0) return null;
        var vertices = new JsonArray();
        foreach (var index in indices) vertices.Add(index);
        return new JsonObject
        {
            ["aweOmtNormalFallback"] = new JsonObject
            {
                ["version"] = 1,
                ["policy"] = "authored-polygon-normal-for-nonfinite-corner",
                ["vertexIndices"] = vertices
            }
        }.ToJsonString();
    }

    /// <summary>Distinguishes unavailable authored normals from finite source directions before normalization.</summary>
    /// <param name="value">The source corner or polygon direction.</param>
    /// <returns>Whether every component is finite.</returns>
    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    /// <summary>
    ///     Converts an engine-space vector to glTF space.
    /// </summary>
    /// <remarks>
    ///     The assets come from 3ds Max, which is right-handed Z-up. Open Media Toolkit stores them Y-up
    ///     by swapping Y and Z, and that swap flips handedness — hence its left-handed DirectX renderer.
    ///     glTF is right-handed Y-up, so composing Max to glTF gives <c>(x, y, z) -&gt; (x, z, -y)</c> in
    ///     Max terms, which in the engine's already-swapped axes is simply a negated Z. Importing the
    ///     coordinates unchanged mirrors the entire scene.
    /// </remarks>
    private static Vector3 ToGltf(Vector3 value)
    {
        return value with { Z = -value.Z };
    }

    private static int ResolveMaterial(
        ReadOnlySpan<byte> omt,
        int materialChunkId,
        ModelDocument document,
        Dictionary<int, ArchiveEntry> materialEntries,
        Dictionary<int, ArchiveEntry> canvasEntries,
        Dictionary<int, int> materialCache,
        Dictionary<int, int> textureCache)
    {
        if (materialChunkId < 0)
        {
            return -1;
        }

        if (materialCache.TryGetValue(materialChunkId, out var cached))
        {
            return cached;
        }

        if (!materialEntries.TryGetValue(materialChunkId, out var entry))
        {
            return -1;
        }

        var parsed = OmMaterialFile.Parse(omt.Slice((int)entry.Offset, (int)entry.Size), entry.Name);
        var textureIndex = ResolveTexture(omt, parsed.TextureChunkId, document, canvasEntries, textureCache);
        var texture = textureIndex >= 0 ? document.Textures[textureIndex] : null;

        var material = new RenderMaterial
        {
            Name = entry.Name,
            // Texture and vertex colour are modulated by the base colour, so an untextured material
            // keeps its diffuse tint while a textured one must not be tinted twice.
            BaseColor = textureIndex >= 0
                ? new Vector4(1f, 1f, 1f, parsed.Alpha)
                : new Vector4(parsed.Diffuse, parsed.Alpha),
            TextureIndex = textureIndex >= 0 ? textureIndex : null,
            // Single-sided, because the game is: every one of the corpus's 66,731 polygons has
            // twoSided = 0, so the engine culls back faces everywhere. Drawing both sides instead
            // z-fights every surface the artists doubled by hand — level1C's stairs carry the same
            // rectangle wound both ways 66 times over, invisible in-game and speckling here.
            DoubleSided = false,
            Unlit = true,
            AlphaMode = ResolveAlphaMode(parsed.Alpha, texture)
        };

        var index = document.Materials.Count;
        document.Materials.Add(material);
        materialCache[materialChunkId] = index;
        return index;
    }

    /// <summary>
    ///     Chooses a glTF alpha mode.
    /// </summary>
    /// <remarks>
    ///     Canvases store transparency as a colour key rather than a gradient, so a keyed texture wants
    ///     alpha <em>testing</em>, not blending — MASK keeps depth writes on, where BLEND would disable
    ///     them and make the level z-fight against itself. A material-level alpha that rounds to a full
    ///     byte is treated as opaque. A texture with a real alpha ramp has to blend regardless, since
    ///     alpha testing has no partial coverage to give it.
    /// </remarks>
    private static ModelAlphaMode ResolveAlphaMode(float materialAlpha, ModelTexture? texture)
    {
        if (materialAlpha < 1f - 1f / 255f || texture?.HasSoftAlpha == true)
        {
            return ModelAlphaMode.Blend;
        }

        return texture?.HasTransparency == true ? ModelAlphaMode.Mask : ModelAlphaMode.Opaque;
    }

    private static int ResolveTexture(
        ReadOnlySpan<byte> omt,
        int canvasChunkId,
        ModelDocument document,
        Dictionary<int, ArchiveEntry> canvasEntries,
        Dictionary<int, int> textureCache)
    {
        if (canvasChunkId < 0)
        {
            return -1;
        }

        if (textureCache.TryGetValue(canvasChunkId, out var cached))
        {
            return cached;
        }

        // Materials in the shipped art sometimes reference a canvas that was removed from the
        // container. The engine renders those surfaces untextured, so do the same.
        if (!canvasEntries.TryGetValue(canvasChunkId, out var entry))
        {
            textureCache[canvasChunkId] = -1;
            return -1;
        }

        var index = document.Textures.Count;
        document.Textures.Add(CanvasTexture.Create(omt, entry));
        textureCache[canvasChunkId] = index;
        return index;
    }
}
