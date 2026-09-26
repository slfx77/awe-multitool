using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>Turns a parsed <c>.ASE</c> scene into a <see cref="LegacyModelDocument" />.</summary>
/// <remarks>
///     Each geometry object becomes one mesh built from its first frame. Later frames share the
///     topology and differ only in vertex positions, so they are carried as morph targets rather than
///     as separate meshes.
/// </remarks>
public static class AseSceneBuilder
{
    /// <summary>Builds a document from a scene, optionally borrowing a sibling file's surface.</summary>
    /// <param name="donor">
    ///     A textured file of the same topology to borrow texture coordinates and materials from. The
    ///     game's animation files carry neither; see <see cref="AseCompanionIndex" />.
    /// </param>
    /// <param name="scene">The parsed model and authored animation frames.</param>
    /// <param name="textures">The existing source-art resolver, when textures are requested.</param>
    /// <param name="cancellationToken">Cancels object/material traversal and source-art discovery and decoding.</param>
    public static LegacyModelDocument Build(
        AseScene scene, GameTextureLibrary? textures = null, AseScene? donor = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();

        var document = new LegacyModelDocument
        {
            Name = scene.Name,
            SourceKind = ModelSourceKind.Ase,
            SourceIdentity = scene.SourceIdentity
        };
        var modelScene = new ModelScene { Name = scene.Name };
        document.Scenes.Add(modelScene);

        var materialCache = new Dictionary<string, int>(StringComparer.Ordinal);
        var index = 0;

        foreach (var obj in scene.Objects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Max's Biped rig exports helper nodes that carry no mesh; two files contain them.
            if (obj.Frames.Count == 0 || AseSurfacePreparation.IsRigNode(obj.Name))
            {
                continue;
            }

            AseSurfacePreparation.WeldOpenBoundaries(obj, cancellationToken: cancellationToken);
            var surface = AseSurfacePreparation.FindSurface(donor, obj, index++);
            var mesh = BuildMesh(scene, obj, surface, document, textures, materialCache, cancellationToken);
            if (mesh.Primitives.Count == 0)
            {
                continue;
            }

            var meshIndex = document.Meshes.Count;
            document.Meshes.Add(mesh);

            var nodeIndex = document.Nodes.Count;
            document.Nodes.Add(new ModelNode { Name = obj.Name, MeshIndex = meshIndex });
            modelScene.RootNodeIndices.Add(nodeIndex);
        }

        document.Animation = BuildAnimation(scene);
        document.ApplyTextureWrapFromUvBounds();
        document.RecomputeTriangleCount();
        cancellationToken.ThrowIfCancellationRequested();
        return document;
    }

    /// <summary>
    ///     Derives the keyframe times shared by the scene's animated objects.
    /// </summary>
    /// <remarks>
    ///     Every animated object in a file keys on the same times — verified across all 171 animated
    ///     files in the corpus — so one track drives the whole document. Max counts in ticks at a fixed
    ///     4,800 to the second; the per-scene <c>FRAMESPEED</c> and <c>TICKSPERFRAME</c> always multiply
    ///     out to exactly that, so the rate never has to be inferred.
    /// </remarks>
    private static ModelMorphAnimation? BuildAnimation(AseScene scene)
    {
        var keyed = scene.Objects
            .Where(static o => o.Frames.Count > 1)
            .OrderByDescending(static o => o.Frames.Count)
            .FirstOrDefault();

        if (keyed is null)
        {
            return null;
        }

        var times = keyed.Frames
            .Select(frame => (float)frame.TimeValue / AseParser.TicksPerSecond)
            .ToArray();

        return new ModelMorphAnimation(scene.Name, times);
    }

    /// <summary>
    ///     Converts a 3ds Max vector to glTF space.
    /// </summary>
    /// <remarks>
    ///     Max is right-handed Z-up and glTF is right-handed Y-up, so the conversion is a rotation about
    ///     X: <c>(x, y, z) -&gt; (x, z, -y)</c>. Its determinant is +1, so unlike the OMT path this one
    ///     preserves handedness and the triangle winding is left alone.
    /// </remarks>
    internal static Vector3 ToGltf(Vector3 value)
    {
        return new Vector3(value.X, value.Z, -value.Y);
    }

    /// <summary>Builds one geometry object and resolves its existing material policy under the caller's lifetime.</summary>
    /// <param name="scene">The original model scene.</param>
    /// <param name="obj">The geometry object being prepared.</param>
    /// <param name="surface">An optional matched surface donor.</param>
    /// <param name="document">The result receiving materials and texture references.</param>
    /// <param name="textures">The borrowed source-art resolver.</param>
    /// <param name="materialCache">The existing material identity index.</param>
    /// <param name="cancellationToken">Cancels material preparation and geometry traversal.</param>
    /// <returns>The prepared mesh, including its existing morph targets.</returns>
    private static ModelMesh BuildMesh(
        AseScene scene,
        AseGeometryObject obj,
        (AseScene Scene, AseGeometryObject Object)? surface,
        LegacyModelDocument document,
        GameTextureLibrary? textures,
        Dictionary<string, int> materialCache, CancellationToken cancellationToken)
    {
        var mesh = new ModelMesh
        {
            Name = obj.Name,
            FrameTimes = obj.Frames.Count > 1
                ? obj.Frames.Select(static frame => (float)frame.TimeValue / AseParser.TicksPerSecond).ToArray()
                : null
        };
        var rest = obj.Frames[0];

        // The surface — texture coordinates and material — may come from a sibling file.
        var surfaceObject = surface?.Object ?? obj;
        var surfaceScene = surface?.Scene ?? scene;
        var surfaceFrame = surface?.Object.Frames[0] ?? rest;

        var material = (uint)surfaceObject.MaterialRef < (uint)surfaceScene.Materials.Count
            ? surfaceScene.Materials[surfaceObject.MaterialRef]
            : null;

        // An object built two-sided by hand must be drawn one-sided, or its two halves fight.
        var doubleSided = !AseSurfacePreparation.HasReversedDuplicateFaces(surfaceFrame);

        // A borrowed surface brings its triangles with it. An animation clip is a stream of vertex
        // positions played against the base mesh, and the engine ignores the clip's own face list
        // entirely — so pairing the clip's faces with the donor's texture faces by position is only
        // right while the two lists agree. Eighteen of Jimmy's clips re-triangulate his brow, and
        // there the mismatch hands twenty-three triangles somebody else's texture coordinates,
        // shredding his forehead.
        var adopted = surface is not null && AseSurfacePreparation.CanAdoptTopology(rest, surfaceFrame);
        var topology = adopted ? surfaceFrame.Faces : rest.Faces;

        // One primitive per sub-material, matching how the faces select them.
        foreach (var group in topology
                     .Select((face, index) => (
                         Face: face,
                         Index: index,
                         // Sub-material selection lives on the surface's faces, not the animation's.
                         MaterialId: (uint)index < (uint)surfaceFrame.Faces.Length
                             ? surfaceFrame.Faces[index].MaterialId
                             : face.MaterialId))
                     .GroupBy(item => item.MaterialId))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var resolved = material?.Resolve(group.Key);
            var materialIndex = ResolveMaterial(
                new SurfaceOrigin(
                    scene.SourceFile ?? scene.Name,
                    surfaceScene.SourceFile ?? surfaceScene.Name),
                resolved, surfaceFrame.TexCoords.Length > 0, doubleSided,
                document, textures, materialCache, cancellationToken);

            var vertices = new List<ModelVertex>();
            var indices = new List<int>();
            var targets = obj.Frames.Count > 1
                ? new List<Vector3>[obj.Frames.Count - 1]
                : null;
            if (targets is not null)
            {
                for (var t = 0; t < targets.Length; t++)
                {
                    targets[t] = [];
                }
            }

            foreach (var (face, faceIndex, _) in group)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AppendFace(
                    obj, rest, surfaceFrame, face, faceIndex, adopted, vertices, indices, targets);
            }

            if (indices.Count == 0)
            {
                continue;
            }

            mesh.Primitives.Add(new ModelPrimitive
            {
                Name = $"{obj.Name}_mat{group.Key}",
                MaterialIndex = materialIndex,
                Vertices = [.. vertices],
                Indices = [.. indices],
                MorphTargets = targets is null ? [] : [.. targets.Select(t => t.ToArray())]
            });
        }

        return mesh;
    }

    /// <summary>
    ///     Emits one triangle, duplicating its corners.
    /// </summary>
    /// <remarks>
    ///     Corners cannot be shared: Max stores normals per face-corner and texture coordinates in their
    ///     own index space, so two faces meeting at a vertex rarely agree on either.
    /// </remarks>
    private static void AppendFace(
        AseGeometryObject obj,
        AseMeshFrame rest,
        AseMeshFrame surface,
        AseFace face,
        int faceIndex,
        bool adoptedTopology,
        List<ModelVertex> vertices,
        List<int> indices,
        List<Vector3>[]? targets)
    {
        Span<int> corners = [face.A, face.B, face.C];

        // Stored corner normals are indexed by the clip's own face order, so once the donor's
        // triangles are in use they belong to different corners. Recompute from the positions.
        var geometricNormal = adoptedTopology ? AseSurfacePreparation.FaceNormal(rest, face) : null;
        var texFace = (uint)faceIndex < (uint)surface.TexFaces.Length
            ? surface.TexFaces[faceIndex]
            : default;
        Span<int> texCorners = [texFace.A, texFace.B, texFace.C];

        var baseIndex = vertices.Count;
        for (var i = 0; i < 3; i++)
        {
            var vertexIndex = corners[i];
            if ((uint)vertexIndex >= (uint)rest.Vertices.Length)
            {
                return;
            }

            var position = ToGltf(rest.Vertices[vertexIndex]);

            var normal = AseSurfacePreparation.CornerNormal(rest, geometricNormal, faceIndex, i, ToGltf, Vector3.UnitY);

            var texCoord = surface.TexFaces.Length > 0 && (uint)texCorners[i] < (uint)surface.TexCoords.Length
                ? surface.TexCoords[texCorners[i]]
                : Vector2.Zero;

            vertices.Add(new ModelVertex(position, Vector3.Normalize(normal), Vector4.One, texCoord));

            // Morph targets are deltas from the rest pose, which is what glTF stores.
            if (targets is null)
            {
                continue;
            }

            for (var t = 0; t < targets.Length; t++)
            {
                var frame = obj.Frames[t + 1];
                var moved = (uint)vertexIndex < (uint)frame.Vertices.Length
                    ? ToGltf(frame.Vertices[vertexIndex])
                    : position;
                targets[t].Add(moved - position);
            }
        }

        indices.Add(baseIndex);
        indices.Add(baseIndex + 1);
        indices.Add(baseIndex + 2);
    }

    /// <summary>Registers textures and copies the common ASE recipe into the existing mutable output model.</summary>
    /// <param name="origin">The mesh and surface identities used by class/donor lookup.</param>
    /// <param name="material">The selected material or class-only fallback.</param>
    /// <param name="hasTexCoords">Whether texture lookup is permitted.</param>
    /// <param name="doubleSided">The existing geometry culling decision.</param>
    /// <param name="document">The existing mutable result and first-name-occurrence texture registry.</param>
    /// <param name="textures">The borrowed game texture adapter.</param>
    /// <param name="cache">The unchanged ordinal material cache.</param>
    /// <param name="cancellationToken">Cancels source-art discovery and selected canvas decoding.</param>
    /// <returns>The registered material index.</returns>
    private static int ResolveMaterial(
        SurfaceOrigin origin,
        AseMaterial? material,
        bool hasTexCoords,
        bool doubleSided,
        LegacyModelDocument document,
        GameTextureLibrary? textures,
        Dictionary<string, int> cache, CancellationToken cancellationToken)
    {
        var key = AseMaterialPreparation.CacheKey(origin.SurfaceFile, material, hasTexCoords, doubleSided);
        if (cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var prepared = AseMaterialPreparation.Resolve(origin.MeshFile, origin.SurfaceFile, material,
            hasTexCoords, doubleSided, textures, cancellationToken);
        var textureIndex = -1;
        var texture = prepared.Texture;
        if (texture is not null)
        {
            textureIndex = document.Textures.FindIndex(t => t.Name == texture.Name);
            if (textureIndex < 0)
            {
                textureIndex = document.Textures.Count;
                document.Textures.Add(texture);
            }
        }

        var registered = textureIndex >= 0 ? document.Textures[textureIndex] : null;
        var shared = prepared.CreateMaterial(textureIndex >= 0 ? new SceneTextureBinding(textureIndex, 0) : null,
            registered?.HasTransparency == true, registered?.HasSoftAlpha == true);

        var index = document.Materials.Count;
        document.Materials.Add(new RenderMaterial
        {
            Name = shared.Name,
            BaseColor = shared.BaseColor,
            TextureIndex = textureIndex >= 0 ? textureIndex : null,
            DoubleSided = shared.DoubleSided,
            Unlit = shared.Unlit,
            AlphaCutoff = shared.AlphaCutoff,
            AlphaMode = shared.AlphaMode switch
            {
                SceneAlphaMode.Opaque => ModelAlphaMode.Opaque,
                SceneAlphaMode.Mask => ModelAlphaMode.Mask,
                SceneAlphaMode.Blend => ModelAlphaMode.Blend,
                _ => throw new InvalidOperationException("The ASE material recipe returned an unsupported alpha mode.")
            }
        });

        cache[key] = index;
        return index;
    }

    /// <summary>Which files a primitive's skin may be looked up under.</summary>
    /// <param name="MeshFile">The file being drawn.</param>
    /// <param name="SurfaceFile">
    ///     The sibling its texture coordinates came from, or the same file when it has its own.
    /// </param>
    private readonly record struct SurfaceOrigin(string MeshFile, string SurfaceFile);
}
