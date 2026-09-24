using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;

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
    public static LegacyModelDocument Build(
        AseScene scene, GameTextureLibrary? textures = null, AseScene? donor = null)
    {
        ArgumentNullException.ThrowIfNull(scene);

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
            // Max's Biped rig exports helper nodes that carry no mesh; two files contain them.
            if (obj.Frames.Count == 0 || IsRigNode(obj.Name))
            {
                continue;
            }

            WeldOpenBoundaries(obj);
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
    ///     Pulls together boundary vertices that nearly touch, closing the hairline gaps between a
    ///     model's parts.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The characters were not stitched watertight: Fowl's single mesh has 39 boundary edges whose
    ///         rings sit 0.2–2.8 units apart — under two centimetres at this game's scale, and no two of
    ///         her 222 vertices share a position. On the game's unantialiased 640×480 output a gap that
    ///         thin never lands on a pixel centre and simply does not exist; a multisampled renderer
    ///         integrates the sliver of background instead and draws a dark seam that grows with distance.
    ///         Closing the gap reproduces what the game showed rather than what the data says.
    ///     </para>
    ///     <para>
    ///         Only vertices on an open edge participate, the tolerance is 1.5% of the object's radius,
    ///         and each cluster moves to its own average — a nudge of at most half the tolerance. The same
    ///         clusters are applied to every animation frame, so the parts stay joined mid-gesture.
    ///     </para>
    /// </remarks>
    private static void WeldOpenBoundaries(AseGeometryObject obj)
    {
        var rest = obj.Frames[0];
        var open = OpenBoundaryVertices(rest);
        if (open.Count < 2)
        {
            return;
        }

        var tolerance = 0.015f * ObjectRadius(rest);
        foreach (var cluster in ClusterByDistance(open, rest.Vertices, tolerance))
        {
            foreach (var vertices in obj.Frames.Select(static frame => frame.Vertices))
            {
                var centre = Vector3.Zero;
                foreach (var vertex in cluster)
                {
                    centre += vertices[vertex];
                }

                centre /= cluster.Count;
                foreach (var vertex in cluster)
                {
                    vertices[vertex] = centre;
                }
            }
        }
    }

    /// <summary>Vertices lying on an edge only one face uses.</summary>
    private static List<int> OpenBoundaryVertices(AseMeshFrame frame)
    {
        var uses = new Dictionary<(int, int), int>();
        foreach (var face in frame.Faces)
        {
            foreach (var (a, b) in (ReadOnlySpan<(int, int)>)
                     [(face.A, face.B), (face.B, face.C), (face.C, face.A)])
            {
                var key = a < b ? (a, b) : (b, a);
                uses[key] = uses.GetValueOrDefault(key) + 1;
            }
        }

        var open = new HashSet<int>();
        foreach (var ((a, b), count) in uses)
        {
            if (count == 1)
            {
                open.Add(a);
                open.Add(b);
            }
        }

        return [.. open];
    }

    private static float ObjectRadius(AseMeshFrame frame)
    {
        var centre = Vector3.Zero;
        foreach (var vertex in frame.Vertices)
        {
            centre += vertex;
        }

        centre /= Math.Max(frame.Vertices.Length, 1);

        var radius = 0f;
        foreach (var vertex in frame.Vertices)
        {
            radius = MathF.Max(radius, Vector3.Distance(vertex, centre));
        }

        return radius;
    }

    /// <summary>Greedy clusters of vertices within <paramref name="tolerance" /> of a seed.</summary>
    private static List<List<int>> ClusterByDistance(
        List<int> candidates, Vector3[] positions, float tolerance)
    {
        var clusters = new List<List<int>>();
        var used = new HashSet<int>();
        foreach (var seed in candidates)
        {
            if (!used.Add(seed))
            {
                continue;
            }

            var cluster = new List<int> { seed };
            foreach (var other in candidates.Where(o =>
                         !used.Contains(o) &&
                         Vector3.Distance(positions[seed], positions[o]) <= tolerance))
            {
                used.Add(other);
                cluster.Add(other);
            }

            if (cluster.Count > 1)
            {
                clusters.Add(cluster);
            }
        }

        return clusters;
    }

    /// <summary>
    ///     Whether an object is part of 3ds Max's Biped rig rather than the model.
    /// </summary>
    /// <remarks>
    ///     Two files — <c>jimpickup</c> and <c>darwinshrink</c> — export the skeleton as solid geometry
    ///     alongside the character, 27 and 23 bone meshes standing in the same space as the body. Drawn
    ///     untextured they read as a second, cruder figure sharing the model. No file in the corpus
    ///     uses these prefixes for real geometry.
    /// </remarks>
    private static bool IsRigNode(string name)
    {
        return name.StartsWith("Bip01", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("biphair", StringComparison.OrdinalIgnoreCase);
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

    /// <summary>
    ///     The object in the donor scene that supplies this object's texture coordinates and material.
    /// </summary>
    /// <remarks>
    ///     Objects are paired by position among the mesh-bearing nodes, and only accepted when the
    ///     topology agrees exactly — the coordinates are indexed per face, so a mismatch would map
    ///     texture to the wrong geometry rather than merely looking off.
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

    /// <summary>
    ///     Whether a clip may be drawn with its donor's triangles rather than its own.
    /// </summary>
    /// <remarks>
    ///     Adopting is right when the clip is a pure vertex-position stream over the donor's mesh, which
    ///     is what the engine assumes of every animation. It is wrong when the clip numbers its vertices
    ///     differently: <c>commandershrink</c> matches its donor's vertex count but not its ordering, and
    ///     the donor's triangles laid over those vertices span three times the surface area, stretched
    ///     right across the model. Comparing the two areas separates the cases by a wide margin — the
    ///     clips that should adopt land within a fraction of a percent of their own area, the one that
    ///     should not lands past three times it.
    /// </remarks>
    private static bool CanAdoptTopology(AseMeshFrame clip, AseMeshFrame donor)
    {
        if (donor.Faces.Length == 0 || clip.Faces.Length == 0)
        {
            return false;
        }

        var own = TriangleArea(clip, clip.Faces);
        var borrowed = TriangleArea(clip, donor.Faces);
        if (own <= 0f || borrowed <= 0f)
        {
            return false;
        }

        var ratio = borrowed / own;
        return ratio is > 0.98f and < 1.02f;
    }

    /// <summary>
    ///     Total area of <paramref name="faces" /> measured over <paramref name="frame" />'s vertices, or
    ///     zero if any face indexes past them.
    /// </summary>
    private static float TriangleArea(AseMeshFrame frame, AseFace[] faces)
    {
        var total = 0f;
        foreach (var face in faces)
        {
            if ((uint)face.A >= (uint)frame.Vertices.Length ||
                (uint)face.B >= (uint)frame.Vertices.Length ||
                (uint)face.C >= (uint)frame.Vertices.Length)
            {
                return 0f;
            }

            var a = frame.Vertices[face.A];
            total += Vector3.Cross(frame.Vertices[face.B] - a, frame.Vertices[face.C] - a).Length();
        }

        return total * 0.5f;
    }

    private static ModelMesh BuildMesh(
        AseScene scene,
        AseGeometryObject obj,
        (AseScene Scene, AseGeometryObject Object)? surface,
        LegacyModelDocument document,
        GameTextureLibrary? textures,
        Dictionary<string, int> materialCache)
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
        var doubleSided = !HasReversedDuplicateFaces(surfaceFrame);

        // A borrowed surface brings its triangles with it. An animation clip is a stream of vertex
        // positions played against the base mesh, and the engine ignores the clip's own face list
        // entirely — so pairing the clip's faces with the donor's texture faces by position is only
        // right while the two lists agree. Eighteen of Jimmy's clips re-triangulate his brow, and
        // there the mismatch hands twenty-three triangles somebody else's texture coordinates,
        // shredding his forehead.
        var adopted = surface is not null && CanAdoptTopology(rest, surfaceFrame);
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
    ///     Whether the object is made two-sided by duplicating faces with reversed winding.
    /// </summary>
    /// <remarks>
    ///     82 of the 254 meshes do this, and the two halves usually carry different texture coordinates
    ///     — <c>smallcagedoor</c>'s twelve pairs all do, which is how its label ends up on one face and
    ///     plain metal on the other. Drawn double-sided both halves land on the same plane and fight for
    ///     the depth test; drawn single-sided, each is culled from the side the other faces.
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

        return HasOpposedCoplanarNeighbours(frame);
    }

    /// <summary>
    ///     Whether a substantial share of edges are walked in both directions by faces whose normals
    ///     oppose.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A surface doubled by hand is not always the same triangles twice. The FerChair's panels are
    ///         each one rectangle built once wound each way but split along <em>different</em> diagonals,
    ///         so no triangle repeats and the duplicate check above stays quiet — while both copies draw at
    ///         identical depth and fight. What does repeat is the rectangle's outline: each boundary edge
    ///         is walked once per winding, and the two owning faces face away from each other. A closed
    ///         solid also walks its edges in both directions, but never like this — its coplanar
    ///         neighbours are wound consistently, so their normals agree, and everything else meets at an
    ///         angle.
    ///     </para>
    ///     <para>
    ///         The share matters as much as the sign. The chair carries 7 opposed edges across 10 faces;
    ///         the characters carry a scattered handful across hundreds — Fowl 3 in 399, Jimmy 5 in 814 —
    ///         where a hair tuft or skirt pleat folds two faces flat against each other. Those meshes are
    ///         genuinely open and must stay double-sided: culling them turns every gap between body parts
    ///         into a hole. One face in ten opposed separates the two populations cleanly.
    ///     </para>
    /// </remarks>
    private static bool HasOpposedCoplanarNeighbours(AseMeshFrame frame)
    {
        var edges = new Dictionary<(int, int), Vector3>();
        var opposed = 0;
        foreach (var face in frame.Faces)
        {
            if (FaceNormal(frame, face) is not { } normal)
            {
                continue;
            }

            foreach (var (a, b) in (ReadOnlySpan<(int, int)>)
                     [(face.A, face.B), (face.B, face.C), (face.C, face.A)])
            {
                if (edges.TryGetValue((b, a), out var opposite) &&
                    Vector3.Dot(opposite, normal) < -0.999f)
                {
                    opposed++;
                }

                edges[(a, b)] = normal;
            }
        }

        return opposed >= 3 && opposed * 10 >= frame.Faces.Length;
    }

    /// <summary>
    ///     The normal for one corner: the recomputed face normal when the donor's triangles are in use,
    ///     otherwise the stored per-corner normal, which is indexed in the clip's own face order.
    /// </summary>
    private static Vector3 CornerNormal(
        AseMeshFrame rest, Vector3? geometricNormal, int faceIndex, int corner)
    {
        if (geometricNormal is { } computed)
        {
            return ToGltf(computed);
        }

        var normalIndex = faceIndex * 3 + corner;
        if ((uint)normalIndex >= (uint)rest.CornerNormals.Length)
        {
            return Vector3.UnitY;
        }

        var stored = ToGltf(rest.CornerNormals[normalIndex]);

        return stored.LengthSquared() < 1e-12f ? Vector3.UnitY : stored;
    }

    private static Vector3? FaceNormal(AseMeshFrame frame, AseFace face)
    {
        if ((uint)face.A >= (uint)frame.Vertices.Length ||
            (uint)face.B >= (uint)frame.Vertices.Length ||
            (uint)face.C >= (uint)frame.Vertices.Length)
        {
            return null;
        }

        var cross = Vector3.Cross(
            frame.Vertices[face.B] - frame.Vertices[face.A],
            frame.Vertices[face.C] - frame.Vertices[face.A]);
        var length = cross.Length();

        return length > 1e-12f ? cross / length : null;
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
        var geometricNormal = adoptedTopology ? FaceNormal(rest, face) : null;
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

            var normal = CornerNormal(rest, geometricNormal, faceIndex, i);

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

    private static int ResolveMaterial(
        SurfaceOrigin origin,
        AseMaterial? material,
        bool hasTexCoords,
        bool doubleSided,
        LegacyModelDocument document,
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
            AlphaMode = ResolveAlphaMode(alpha, textureIndex >= 0 ? document.Textures[textureIndex] : null)
        });

        cache[key] = index;
        return index;
    }

    /// <summary>
    ///     Picks how a material's transparency is drawn.
    /// </summary>
    /// <remarks>
    ///     A colour key alpha-tests, which keeps depth writes on. A real alpha ramp cannot: alpha
    ///     testing has no partial coverage, so a feathered edge gets a hard cutoff at half opacity and
    ///     turns jagged. The first two generations only ever have the key; the later ones ship Targas
    ///     with genuine ramps.
    /// </remarks>
    private static ModelAlphaMode ResolveAlphaMode(float alpha, ModelTexture? texture)
    {
        if (alpha < 1f - 1f / 255f || texture?.HasSoftAlpha == true)
        {
            return ModelAlphaMode.Blend;
        }

        return texture?.HasTransparency == true ? ModelAlphaMode.Mask : ModelAlphaMode.Opaque;
    }

    /// <summary>Which files a primitive's skin may be looked up under.</summary>
    /// <param name="MeshFile">The file being drawn.</param>
    /// <param name="SurfaceFile">
    ///     The sibling its texture coordinates came from, or the same file when it has its own.
    /// </param>
    private readonly record struct SurfaceOrigin(string MeshFile, string SurfaceFile);
}
