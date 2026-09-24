using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>
///     Turns the geometry inside an OMT container into a <see cref="LegacyModelDocument" />.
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
    public static LegacyModelDocument BuildScene(ReadOnlySpan<byte> omt, string name, bool includeCollision = false,
        string? sourceIdentity = null)
    {
        using var input = new OmSceneInput(omt);
        return Build(input, input.Entries.Where(e => e.Directory == OmtFile.ShapeType), name, includeCollision,
            sourceIdentity);
    }

    /// <summary>Builds the complete scene from retained directory and leaf reads without copying the container.</summary>
    /// <param name="source">The caller-owned container, retained until conversion finishes.</param>
    /// <param name="name">The scene's display name.</param>
    /// <param name="includeCollision">Whether unresolved-material polygons remain in the converted geometry.</param>
    /// <param name="sourceIdentity">The caller's container identity, independent of the display name.</param>
    /// <param name="cancellationToken">Cancels leaf parsing and conversion together with the source lifetime.</param>
    /// <returns>Owned geometry and textures, using the same material and coordinate rules as the span path.</returns>
    /// <exception cref="OperationCanceledException">The source or conversion is canceled.</exception>
    public static LegacyModelDocument BuildScene(OmSceneSource source, string name, bool includeCollision = false,
        string? sourceIdentity = null, CancellationToken cancellationToken = default)
    {
        using var input = new OmSceneInput(source, cancellationToken);
        return Build(input, input.Entries.Where(e => e.Directory == OmtFile.ShapeType), name, includeCollision,
            sourceIdentity);
    }

    /// <summary>Builds a document containing a single named shape.</summary>
    /// <param name="omt">The borrowed complete OMT container, including companions.</param>
    /// <param name="shapeEntry">The exact shape occurrence selected from this container.</param>
    /// <param name="name">The document's display name.</param>
    /// <param name="includeCollision">Whether unresolved-material polygons are included explicitly.</param>
    /// <param name="sourceIdentity">The caller's container and shape-occurrence identity.</param>
    /// <returns>The selected shape with the same material and coordinate policy as whole-scene conversion.</returns>
    public static LegacyModelDocument BuildShape(
        ReadOnlySpan<byte> omt, ArchiveEntry shapeEntry, string name, bool includeCollision = false,
        string? sourceIdentity = null)
    {
        ArgumentNullException.ThrowIfNull(shapeEntry);
        using var input = new OmSceneInput(omt);
        return Build(input, [shapeEntry], name, includeCollision, sourceIdentity);
    }

    /// <summary>Builds one exact retained shape occurrence and only the materials and canvases it references.</summary>
    /// <param name="source">The caller-owned container and directory snapshot.</param>
    /// <param name="shapeEntry">The original selected occurrence from the source directory.</param>
    /// <param name="name">The document's display name.</param>
    /// <param name="includeCollision">Whether unresolved-material polygons are retained.</param>
    /// <param name="sourceIdentity">The caller's container and occurrence identity.</param>
    /// <param name="cancellationToken">Cancels parsing and conversion together with the source lifetime.</param>
    /// <returns>Owned selected geometry and textures independent of the retained source.</returns>
    /// <exception cref="ArgumentException">The selected occurrence belongs to another directory snapshot.</exception>
    /// <exception cref="OperationCanceledException">The source or conversion is canceled.</exception>
    public static LegacyModelDocument BuildShape(OmSceneSource source, ArchiveEntry shapeEntry, string name,
        bool includeCollision = false, string? sourceIdentity = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shapeEntry);
        using var input = new OmSceneInput(source, cancellationToken);
        return Build(input, [shapeEntry], name, includeCollision, sourceIdentity);
    }

    /// <summary>Converts selected occurrences while sharing only container-local material and texture identities.</summary>
    /// <param name="input">The scoped span or retained-source adapter.</param>
    /// <param name="shapeEntries">Selected occurrences in original conversion order.</param>
    /// <param name="name">The resulting scene and document label.</param>
    /// <param name="includeCollision">Whether missing-material polygons are included.</param>
    /// <param name="sourceIdentity">The caller's stable source identity.</param>
    /// <returns>Owned normalized content with container-local material and texture reuse.</returns>
    private static LegacyModelDocument Build(
        OmSceneInput input,
        IEnumerable<ArchiveEntry> shapeEntries,
        string name,
        bool includeCollision,
        string? sourceIdentity)
    {
        input.CheckCancellation();
        var document = new LegacyModelDocument { Name = name, SourceKind = ModelSourceKind.Omt, SourceIdentity = sourceIdentity };
        var scene = new ModelScene { Name = name };
        document.Scenes.Add(scene);

        var materialEntries = input.Entries
            .Where(e => e.Directory == OmtFile.MaterialType)
            .ToDictionary(e => e.Id);
        var canvasEntries = input.Entries
            .Where(e => e.Directory == OmtFile.CanvasType)
            .ToDictionary(e => e.Id);

        var materialCache = new Dictionary<int, int>();
        var textureCache = new Dictionary<int, int>();

        foreach (var entry in shapeEntries)
        {
            input.CheckCancellation();
            var shape = input.ReadShape(entry);
            var mesh = BuildMesh(
                input, shape, document, materialEntries, canvasEntries, materialCache, textureCache, includeCollision);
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
        input.CheckCancellation();
        return document;
    }

    /// <summary>Groups one shape by its original material links and converts the drawable polygons.</summary>
    /// <param name="input">The borrowed source used only for required material and canvas reads.</param>
    /// <param name="shape">The already decoded authored shape.</param>
    /// <param name="document">The output document receiving shared material and texture entries.</param>
    /// <param name="materialEntries">The original container-local material lookup.</param>
    /// <param name="canvasEntries">The original container-local canvas lookup.</param>
    /// <param name="materialCache">Already converted material indices.</param>
    /// <param name="textureCache">Already converted texture indices, including missing-canvas results.</param>
    /// <param name="includeCollision">Whether unresolved-material polygons are retained.</param>
    /// <returns>One converted mesh with the existing polygon order and normal provenance.</returns>
    private static ModelMesh BuildMesh(
        OmSceneInput input,
        OmShape shape,
        LegacyModelDocument document,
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
            input.CheckCancellation();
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
                input, group.Key, document, materialEntries, canvasEntries, materialCache, textureCache);

            var vertices = new List<SceneVertex>();
            var indices = new List<int>();
            var normalFallbackVertices = new List<int>();

            foreach (var polygon in group)
            {
                input.CheckCancellation();
                OmtPolygonPreparation.Append(polygon, shape, vertices, indices, normalFallbackVertices,
                    input.CancellationToken);
            }

            if (indices.Count == 0)
            {
                continue;
            }

            mesh.Primitives.Add(new ModelPrimitive
            {
                Name = $"{shape.Name}_mat{group.Key}",
                MaterialIndex = materialIndex,
                Vertices = [.. vertices.Select(static vertex => new ModelVertex(
                    vertex.Position, vertex.Normal, vertex.Color, vertex.TexCoord))],
                Indices = [.. indices],
                ExtrasJson = OmtPolygonPreparation.Metadata(normalFallbackVertices)
            });
        }

        return mesh;
    }

    /// <summary>Converts one original material link and reuses its result across selected shapes.</summary>
    /// <param name="input">The source of bounded material and canvas reads.</param>
    /// <param name="materialChunkId">The authored link, or a negative missing-material marker.</param>
    /// <param name="document">The output document receiving material and texture data.</param>
    /// <param name="materialEntries">The container-local material lookup.</param>
    /// <param name="canvasEntries">The container-local canvas lookup.</param>
    /// <param name="materialCache">Previously converted material indices.</param>
    /// <param name="textureCache">Previously converted canvas indices.</param>
    /// <returns>The output material index, or -1 for an unresolved material.</returns>
    private static int ResolveMaterial(
        OmSceneInput input,
        int materialChunkId,
        LegacyModelDocument document,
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

        var parsed = input.ReadMaterial(entry);
        var textureIndex = ResolveTexture(input, parsed.TextureChunkId, document, canvasEntries, textureCache);
        var texture = textureIndex >= 0 ? document.Textures[textureIndex] : null;
        var prepared = OmtMaterialPreparation.Create(entry.Name, parsed,
            textureIndex >= 0 ? new SceneTextureBinding(textureIndex, 0) : null,
            texture?.HasTransparency == true, texture?.HasSoftAlpha == true);

        var material = new RenderMaterial
        {
            Name = prepared.Name,
            BaseColor = prepared.BaseColor,
            TextureIndex = prepared.Texture?.ImageIndex,
            DoubleSided = prepared.DoubleSided,
            Unlit = prepared.Unlit,
            AlphaCutoff = prepared.AlphaCutoff,
            AlphaMode = prepared.AlphaMode switch
            {
                SceneAlphaMode.Opaque => ModelAlphaMode.Opaque,
                SceneAlphaMode.Mask => ModelAlphaMode.Mask,
                SceneAlphaMode.Blend => ModelAlphaMode.Blend,
                _ => throw new InvalidOperationException("OMT material preparation returned an unsupported alpha mode.")
            }
        };

        var index = document.Materials.Count;
        document.Materials.Add(material);
        materialCache[materialChunkId] = index;
        return index;
    }

    /// <summary>Decodes a linked canvas once while retaining the original missing-canvas behavior.</summary>
    /// <param name="input">The source of bounded canvas reads.</param>
    /// <param name="canvasChunkId">The material's authored canvas link.</param>
    /// <param name="document">The output document receiving owned PNG pixels.</param>
    /// <param name="canvasEntries">The container-local canvas lookup.</param>
    /// <param name="textureCache">Converted indices and cached missing-canvas markers.</param>
    /// <returns>The output texture index, or -1 when the canvas is absent.</returns>
    private static int ResolveTexture(
        OmSceneInput input,
        int canvasChunkId,
        LegacyModelDocument document,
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
        document.Textures.Add(input.ReadTexture(entry));
        textureCache[canvasChunkId] = index;
        return index;
    }
}
