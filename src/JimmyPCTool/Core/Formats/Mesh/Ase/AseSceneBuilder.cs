using System.Numerics;
using JimmyPCTool.Core.Formats.Mesh.Conversion;

namespace JimmyPCTool.Core.Formats.Mesh.Ase;

/// <summary>Turns a parsed <c>.ASE</c> scene into a <see cref="ModelDocument"/>.</summary>
/// <remarks>
/// Each geometry object becomes one mesh built from its first frame. Later frames share the
/// topology and differ only in vertex positions, so they are carried as morph targets rather than
/// as separate meshes.
/// </remarks>
public static class AseSceneBuilder
{
    /// <summary>Builds a document from a scene, optionally borrowing a sibling file's surface.</summary>
    /// <param name="donor">
    /// A textured file of the same topology to borrow texture coordinates and materials from. The
    /// game's animation files carry neither; see <see cref="AseCompanionIndex"/>.
    /// </param>
    public static ModelDocument Build(
        AseScene scene, GameTextureLibrary? textures = null, AseScene? donor = null)
    {
        ArgumentNullException.ThrowIfNull(scene);

        var document = new ModelDocument { Name = scene.Name };
        var modelScene = new ModelScene { Name = scene.Name };
        document.Scenes.Add(modelScene);

        var materialCache = new Dictionary<string, int>(StringComparer.Ordinal);
        var index = 0;

        foreach (var obj in scene.Objects)
        {
            // Max's Biped rig exports helper nodes that carry no mesh; two files contain them.
            if (obj.Frames.Count == 0 || IsRigNode(obj.Name))
            {
                continue;
            }

            var surface = FindSurface(donor, obj, index++);
            var mesh = BuildMesh(scene, obj, surface, document, textures, materialCache);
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
        return document;
    }

    /// <summary>
    /// Whether an object is part of 3ds Max's Biped rig rather than the model.
    /// </summary>
    /// <remarks>
    /// Two files — <c>jimpickup</c> and <c>darwinshrink</c> — export the skeleton as solid geometry
    /// alongside the character, 27 and 23 bone meshes standing in the same space as the body. Drawn
    /// untextured they read as a second, cruder figure sharing the model. No file in the corpus
    /// uses these prefixes for real geometry.
    /// </remarks>
    private static bool IsRigNode(string name) =>
        name.StartsWith("Bip01", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("biphair", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Derives the keyframe times shared by the scene's animated objects.
    /// </summary>
    /// <remarks>
    /// Every animated object in a file keys on the same times — verified across all 171 animated
    /// files in the corpus — so one track drives the whole document. Max counts in ticks at a fixed
    /// 4,800 to the second; the per-scene <c>FRAMESPEED</c> and <c>TICKSPERFRAME</c> always multiply
    /// out to exactly that, so the rate never has to be inferred.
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
    /// Converts a 3ds Max vector to glTF space.
    /// </summary>
    /// <remarks>
    /// Max is right-handed Z-up and glTF is right-handed Y-up, so the conversion is a rotation about
    /// X: <c>(x, y, z) -&gt; (x, z, -y)</c>. Its determinant is +1, so unlike the OMT path this one
    /// preserves handedness and the triangle winding is left alone.
    /// </remarks>
    internal static Vector3 ToGltf(Vector3 value) => new(value.X, value.Z, -value.Y);

    /// <summary>
    /// The object in the donor scene that supplies this object's texture coordinates and material.
    /// </summary>
    /// <remarks>
    /// Objects are paired by position among the mesh-bearing nodes, and only accepted when the
    /// topology agrees exactly — the coordinates are indexed per face, so a mismatch would map
    /// texture to the wrong geometry rather than merely looking off.
    /// </remarks>
    private static (AseScene Scene, AseGeometryObject Object)? FindSurface(
        AseScene? donor, AseGeometryObject obj, int index)
    {
        if (donor is null || obj.Frames[0].TexCoords.Length > 0)
        {
            return null;
        }

        var candidates = donor.Objects.Where(static o => o.Frames.Count > 0).ToArray();
        if ((uint)index >= (uint)candidates.Length)
        {
            return null;
        }

        var candidate = candidates[index];
        var theirs = candidate.Frames[0];
        var ours = obj.Frames[0];

        return theirs.Vertices.Length == ours.Vertices.Length && theirs.Faces.Length == ours.Faces.Length
            ? (donor, candidate)
            : null;
    }

    private static ModelMesh BuildMesh(
        AseScene scene,
        AseGeometryObject obj,
        (AseScene Scene, AseGeometryObject Object)? surface,
        ModelDocument document,
        GameTextureLibrary? textures,
        Dictionary<string, int> materialCache)
    {
        var mesh = new ModelMesh { Name = obj.Name };
        var rest = obj.Frames[0];

        // The surface — texture coordinates and material — may come from a sibling file.
        var surfaceObject = surface?.Object ?? obj;
        var surfaceScene = surface?.Scene ?? scene;
        var surfaceFrame = surface?.Object.Frames[0] ?? rest;

        var material = (uint)surfaceObject.MaterialRef < (uint)surfaceScene.Materials.Count
            ? surfaceScene.Materials[surfaceObject.MaterialRef]
            : null;

        // An object built two-sided by hand must be drawn one-sided, or its two halves fight.
        var doubleSided = !HasReversedDuplicateFaces(surfaceFrame);

        // One primitive per sub-material, matching how the faces select them.
        foreach (var group in rest.Faces
            .Select((face, index) => (
                Face: face,
                Index: index,
                // Sub-material selection lives on the surface's faces, not the animation's.
                MaterialId: (uint)index < (uint)surfaceFrame.Faces.Length
                    ? surfaceFrame.Faces[index].MaterialId
                    : face.MaterialId))
            .GroupBy(item => item.MaterialId))
        {
            var resolved = material?.Resolve(group.Key);
            var materialIndex = ResolveMaterial(
                new SurfaceOrigin(
                    scene.SourceFile ?? scene.Name,
                    surfaceScene.SourceFile ?? surfaceScene.Name),
                resolved, surfaceFrame.TexCoords.Length > 0, doubleSided,
                document, textures, materialCache);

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
                AppendFace(obj, rest, surfaceFrame, face, faceIndex, vertices, indices, targets);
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
                MorphTargets = targets is null ? [] : [.. targets.Select(t => t.ToArray())],
            });
        }

        return mesh;
    }

    /// <summary>
    /// Whether the object is made two-sided by duplicating faces with reversed winding.
    /// </summary>
    /// <remarks>
    /// 82 of the 254 meshes do this, and the two halves usually carry different texture coordinates
    /// — <c>smallcagedoor</c>'s twelve pairs all do, which is how its label ends up on one face and
    /// plain metal on the other. Drawn double-sided both halves land on the same plane and fight for
    /// the depth test; drawn single-sided, each is culled from the side the other faces.
    /// </remarks>
    private static bool HasReversedDuplicateFaces(AseMeshFrame frame)
    {
        var seen = new HashSet<(int, int, int)>();
        foreach (var face in frame.Faces)
        {
            Span<int> corners = [face.A, face.B, face.C];
            corners.Sort();
            if (!seen.Add((corners[0], corners[1], corners[2])))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Emits one triangle, duplicating its corners.
    /// </summary>
    /// <remarks>
    /// Corners cannot be shared: Max stores normals per face-corner and texture coordinates in their
    /// own index space, so two faces meeting at a vertex rarely agree on either.
    /// </remarks>
    private static void AppendFace(
        AseGeometryObject obj,
        AseMeshFrame rest,
        AseMeshFrame surface,
        AseFace face,
        int faceIndex,
        List<ModelVertex> vertices,
        List<int> indices,
        List<Vector3>[]? targets)
    {
        Span<int> corners = [face.A, face.B, face.C];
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

            var normalIndex = (faceIndex * 3) + i;
            var normal = (uint)normalIndex < (uint)rest.CornerNormals.Length
                ? ToGltf(rest.CornerNormals[normalIndex])
                : Vector3.UnitY;
            if (normal.LengthSquared() < 1e-12f)
            {
                normal = Vector3.UnitY;
            }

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

    /// <summary>Which files a primitive's skin may be looked up under.</summary>
    /// <param name="MeshFile">The file being drawn.</param>
    /// <param name="SurfaceFile">
    /// The sibling its texture coordinates came from, or the same file when it has its own.
    /// </param>
    private readonly record struct SurfaceOrigin(string MeshFile, string SurfaceFile);

    private static int ResolveMaterial(
        SurfaceOrigin origin,
        AseMaterial? material,
        bool hasTexCoords,
        bool doubleSided,
        ModelDocument document,
        GameTextureLibrary? textures,
        Dictionary<string, int> cache)
    {
        var key = $"{origin.SurfaceFile}|{material?.Name}|{material?.DiffuseBitmap}|" +
                  $"{hasTexCoords}|{doubleSided}";
        if (cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        // The class table names the skin; the material's own bitmap path is a dead reference to the
        // artist's drive and only gets a say for meshes no class claims. A mesh with no material at
        // all still gets its class texture, which is how the poses that ship without one are drawn.
        // A mesh with no coordinates cannot wear a texture: every corner would sample the same
        // texel, painting the model one flat colour picked from the corner of the sheet.
        var textureIndex = -1;
        var texture = hasTexCoords
            ? textures?.ResolveForMesh(origin.MeshFile, material?.DiffuseBitmap, origin.SurfaceFile)
            : null;
        if (texture is not null)
        {
            textureIndex = document.Textures.FindIndex(t => t.Name == texture.Name);
            if (textureIndex < 0)
            {
                textureIndex = document.Textures.Count;
                document.Textures.Add(texture);
            }
        }

        // Max stores transparency, glTF stores opacity.
        var alpha = Math.Clamp(1f - (material?.Transparency ?? 0f), 0f, 1f);
        var diffuse = material?.Diffuse ?? Vector3.One;

        var index = document.Materials.Count;
        document.Materials.Add(new RenderMaterial
        {
            Name = material?.Name ?? "class",
            BaseColor = textureIndex >= 0
                ? new Vector4(1f, 1f, 1f, alpha)
                : new Vector4(diffuse, alpha),
            TextureIndex = textureIndex >= 0 ? textureIndex : null,
            DoubleSided = doubleSided,
            // Unlit, like the level geometry. A PBR response gives these surfaces a specular lobe
            // they never had: even at roughness 1 the dielectric Fresnel term climbs towards white
            // at grazing angles, so a character seen from below washes out as though fogged.
            Unlit = true,
            AlphaMode = ResolveAlphaMode(alpha, textureIndex >= 0 && document.Textures[textureIndex].HasTransparency),
        });

        cache[key] = index;
        return index;
    }

    private static ModelAlphaMode ResolveAlphaMode(float alpha, bool keyedTexture)
    {
        if (alpha < 1f - (1f / 255f))
        {
            return ModelAlphaMode.Blend;
        }

        return keyedTexture ? ModelAlphaMode.Mask : ModelAlphaMode.Opaque;
    }
}
