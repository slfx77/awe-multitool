// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Prepares the existing ASE appearance directly for Shared native presentation, without a legacy model or GLB round trip.</summary>
/// <remarks>This is a derived presentation, not the original-source reader. Original parsed frame data remains
/// separate from welded positions and borrowed surfaces. Source conversion continues through AseModelSourceReader.</remarks>
internal static class AseModelAppearanceBuilder
{
    internal const string Profile = "awt-ase-appearance-v1";
    private const long MaximumBytes = 512L * 1024 * 1024;
    private const long MaximumWeldComparisons = 64L * 1024 * 1024;

    /// <summary>Builds independently owned Y-up geometry while preserving AWE's established surface and animation choices.</summary>
    /// <param name="scene">Borrowed parser output; no array or object is mutated.</param>
    /// <param name="textures">Borrowed game texture resolver, retaining its class, donor and material precedence.</param>
    /// <param name="donor">Borrowed surface donor already selected by the application's companion rules.</param>
    /// <param name="cancellationToken">Cancels preparation and boundary comparisons before a partial document escapes.</param>
    /// <returns>Shared geometry, ordinary materials, complete relative morph targets and explicit derivation metadata.</returns>
    /// <exception cref="InvalidDataException">Visible geometry has invalid indices or inconsistent point domains.</exception>
    /// <exception cref="NotSupportedException">Source retention, geometry, timing or boundary work exceeds the supported bounds.</exception>
    internal static ModelDocument Build(AseScene scene, IAseTextureLibrary? textures = null, AseScene? donor = null,
        CancellationToken cancellationToken = default) =>
        Build(scene, textures, donor, AseAppearanceOptions.None, cancellationToken);

    /// <summary>Builds the same direct appearance with explicitly captured level material choices.</summary>
    /// <param name="scene">Borrowed parser output, preserved without mutation.</param>
    /// <param name="textures">The existing game texture resolver, borrowed through preparation.</param>
    /// <param name="donor">The donor selected by the unchanged application topology and class rules.</param>
    /// <param name="appearance">Immutable fallback and additive choices; game interpretation remains with the caller.</param>
    /// <param name="cancellationToken">Cancels geometry, material resolution and publication.</param>
    /// <returns>Owned Shared geometry and materials without constructing a legacy model.</returns>
    internal static ModelDocument Build(AseScene scene, IAseTextureLibrary? textures, AseScene? donor,
        AseAppearanceOptions appearance, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(appearance);
        ValidateBudget(scene, donor, cancellationToken);
        var materials = new AseAppearanceMaterials(textures, cancellationToken);
        var nodes = new List<SceneNode>();
        var meshes = new List<SceneMesh>();
        var tracks = new List<SceneMorphTrack>();
        var metadata = new AseAppearanceMetadata();
        var surfaceOrdinal = 0;
        var duration = 0f;
        for (var objectIndex = 0; objectIndex < scene.Objects.Count; objectIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var original = scene.Objects[objectIndex];
            metadata.Capture(original, objectIndex, "source", cancellationToken);
            var hidden = AseSurfacePreparation.IsRigNode(original.Name);
            int? meshIndex = null;
            var details = new JsonObject { ["sourceObjectIndex"] = objectIndex, ["rigHidden"] = hidden };
            if (original.Frames.Count > 0 && !hidden)
            {
                var obj = CopyPositions(original, cancellationToken);
                var clusters = AseSurfacePreparation.WeldOpenBoundaries(obj, MaximumWeldComparisons, cancellationToken);
                var surface = AseSurfacePreparation.FindSurface(donor, obj, surfaceOrdinal++);
                var rest = obj.Frames[0];
                var surfaceFrame = surface?.Object.Frames[0] ?? rest;
                var adopted = surface is not null && AseSurfacePreparation.CanAdoptTopology(rest, surfaceFrame);
                var donorIndex = surface is { } selected ? IndexOf(selected.Scene.Objects, selected.Object) : (int?)null;
                details["donorObjectIndex"] = donorIndex;
                details["donorSource"] = surface?.Scene.SourceIdentity ?? surface?.Scene.SourceFile;
                details["donorTopologyAdopted"] = adopted;
                details["normalRule"] = adopted ? "welded-rest-face-normal" : "rest-corner-normal-with-y-up-fallback";
                details["weldClusters"] = new JsonArray(clusters.Select(cluster =>
                    (JsonNode)new JsonArray(cluster.Select(point => (JsonNode)JsonValue.Create(point)).ToArray())).ToArray());
                if (surface is { } borrowed)
                    metadata.Capture(borrowed.Object, objectIndex, "donor", cancellationToken);
                var primitives = BuildPrimitives(scene, obj, surface, materials, adopted, cancellationToken);
                if (primitives.Count > 0)
                {
                    meshIndex = meshes.Count;
                    meshes.Add(new SceneMesh(obj.Name, primitives, Timing(obj)));
                    if (obj.Frames.Count > 1)
                    {
                        var track = BuildTrack(objectIndex, obj.Frames, cancellationToken);
                        tracks.Add(track);
                        duration = Math.Max(duration, track.Times[^1]);
                    }
                }
            }
            nodes.Add(new SceneNode(original.Name, Matrix4x4.Identity, meshIndex: meshIndex,
                extrasJson: new JsonObject { ["aweAseAppearance"] = details }.ToJsonString()));
        }
        materials.Complete(meshes, appearance);
        SceneAnimation[] animations = tracks.Count == 0 ? [] :
            [new SceneAnimation(scene.Name, tracks, durationSeconds: duration)];
        var document = new ModelDocument("ase", scene.Name,
            [new SceneDefinition(scene.Name, Enumerable.Range(0, nodes.Count))], nodes, meshes,
            materials.Materials, materials.Images, materials.Samplers, animations,
            sourceIdentity: scene.SourceIdentity, units: SceneUnits.Unknown,
            sourceBasis: new SceneSourceBasis(Vector3.UnitY, Vector3.UnitZ, SceneHandedness.RightHanded,
                normalizedByReader: true, provenance: SceneValueProvenance.ReverseEngineered,
                evidence: "Derived presentation uses Shared's Y-up/Z-forward convention. Source Z-up positions were rotated (x,y,z) -> (x,z,-y), retaining the existing game-coordinate scale; physical units remain unknown."),
            nativeStates: metadata.States, diagnostics:
            [new SceneDiagnostic("awt.ase.derived-appearance", DocumentText.Raw(
                "Prepared appearance uses boundary welding, optional donor surfaces, rest normals and linear pose interpolation. Parsed source frames are retained separately; this presentation is not the original-source conversion."))],
            extrasJson: new JsonObject { ["aweAseAppearanceProfile"] = Profile }.ToJsonString());
        SceneValidation.Validate(document, cancellationToken);
        return document;
    }

    /// <summary>Emits existing surface-material groups in encounter order, retaining donor UVs even when its topology is rejected.</summary>
    private static List<ScenePrimitive> BuildPrimitives(AseScene scene, AseGeometryObject obj,
        (AseScene Scene, AseGeometryObject Object)? surface, AseAppearanceMaterials materials, bool adopted,
        CancellationToken token)
    {
        var rest = obj.Frames[0];
        var surfaceObject = surface?.Object ?? obj;
        var surfaceScene = surface?.Scene ?? scene;
        var surfaceFrame = surfaceObject.Frames[0];
        var material = (uint)surfaceObject.MaterialRef < (uint)surfaceScene.Materials.Count
            ? surfaceScene.Materials[surfaceObject.MaterialRef] : null;
        var topology = adopted ? surfaceFrame.Faces : rest.Faces;
        var doubleSided = !AseSurfacePreparation.HasReversedDuplicateFaces(surfaceFrame);
        var groups = new Dictionary<int, List<int>>();
        for (var index = 0; index < topology.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var key = index < surfaceFrame.Faces.Length ? surfaceFrame.Faces[index].MaterialId : topology[index].MaterialId;
            if (!groups.TryGetValue(key, out var faces))
            {
                faces = [];
                groups.Add(key, faces);
            }
            faces.Add(index);
        }
        var result = new List<ScenePrimitive>();
        foreach (var (key, faces) in groups)
        {
            token.ThrowIfCancellationRequested();
            var materialIndex = materials.Resolve(scene.SourceFile ?? scene.Name, surfaceScene.SourceFile ?? surfaceScene.Name,
                material?.Resolve(key), surfaceFrame.TexCoords.Length > 0, doubleSided);
            var vertices = new SceneVertex[checked(faces.Count * 3)];
            var targets = Enumerable.Range(1, obj.Frames.Count - 1).Select(_ => new Vector3[vertices.Length]).ToArray();
            for (var ordinal = 0; ordinal < faces.Count; ordinal++)
            {
                token.ThrowIfCancellationRequested();
                var faceIndex = faces[ordinal];
                var face = topology[faceIndex];
                var normal = adopted ? AseSurfacePreparation.FaceNormal(rest, face) : null;
                var textureFace = faceIndex < surfaceFrame.TexFaces.Length ? surfaceFrame.TexFaces[faceIndex] : default;
                for (var corner = 0; corner < 3; corner++)
                {
                    var point = corner switch { 0 => face.A, 1 => face.B, _ => face.C };
                    if ((uint)point >= (uint)rest.Vertices.Length)
                        throw new InvalidDataException("ASE presentation contains a triangle outside its source point domain.");
                    var index = ordinal * 3 + corner;
                    var position = AseSceneBuilder.ToGltf(rest.Vertices[point]);
                    var direction = AseSurfacePreparation.CornerNormal(rest, normal, faceIndex, corner, AseSceneBuilder.ToGltf, Vector3.UnitY);
                    var texturePoint = corner switch { 0 => textureFace.A, 1 => textureFace.B, _ => textureFace.C };
                    var uv = surfaceFrame.TexFaces.Length > 0 && (uint)texturePoint < (uint)surfaceFrame.TexCoords.Length
                        ? surfaceFrame.TexCoords[texturePoint] : Vector2.Zero;
                    vertices[index] = new SceneVertex(position, Vector3.Normalize(direction), Vector4.One, uv);
                    for (var target = 0; target < targets.Length; target++)
                    {
                        token.ThrowIfCancellationRequested();
                        targets[target][index] = AseSceneBuilder.ToGltf(obj.Frames[target + 1].Vertices[point]) - position;
                    }
                }
            }
            result.Add(new ScenePrimitive($"{obj.Name}_mat{key}", vertices, Enumerable.Range(0, vertices.Length),
                materialIndex, SceneColorEncoding.UnsignedByteNormalized,
                targets.Select((values, index) => new SceneMorphTarget("pose_" + (index + 1), values))));
        }
        return result;
    }

    /// <summary>Copies only arrays the welding algorithm mutates; other borrowed parser arrays never escape the builder.</summary>
    private static AseGeometryObject CopyPositions(AseGeometryObject original, CancellationToken token)
    {
        var rest = original.Frames[0];
        foreach (var face in rest.Faces)
        {
            token.ThrowIfCancellationRequested();
            if ((uint)face.A >= (uint)rest.Vertices.Length || (uint)face.B >= (uint)rest.Vertices.Length ||
                (uint)face.C >= (uint)rest.Vertices.Length)
                throw new InvalidDataException("ASE presentation contains an invalid boundary point index.");
        }
        var frames = new List<AseMeshFrame>(original.Frames.Count);
        foreach (var frame in original.Frames)
        {
            token.ThrowIfCancellationRequested();
            if (frame.Vertices.Length != original.Frames[0].Vertices.Length)
                throw new InvalidDataException("ASE presentation requires one point domain across every pose.");
            frames.Add(new AseMeshFrame
            {
                TimeValue = frame.TimeValue,
                Vertices = (Vector3[])frame.Vertices.Clone(),
                Faces = frame.Faces,
                TexCoords = frame.TexCoords,
                SourceTexCoords = frame.SourceTexCoords,
                TexFaces = frame.TexFaces,
                CornerNormals = frame.CornerNormals,
                FaceNormals = frame.FaceNormals,
                CornerNormalVertexIndices = frame.CornerNormalVertexIndices
            });
        }
        return new AseGeometryObject
        {
            Name = original.Name,
            MaterialRef = original.MaterialRef,
            NodeTransform = original.NodeTransform,
            Frames = frames
        };
    }

    /// <summary>Uses absolute source ticks and the last authored pose at each coincident time, matching existing playback.</summary>
    private static SceneMorphTrack BuildTrack(int node, IReadOnlyList<AseMeshFrame> frames, CancellationToken token)
    {
        var lastAtTime = new SortedDictionary<float, int>();
        for (var index = 0; index < frames.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var seconds = (float)frames[index].TimeValue / AseParser.TicksPerSecond;
            if (seconds < 0 || !float.IsFinite(seconds))
                throw new NotSupportedException("ASE preview cannot present negative or nonfinite pose times.");
            lastAtTime[seconds] = index;
        }
        var targets = frames.Count - 1;
        var weights = new float[checked(lastAtTime.Count * targets)];
        var key = 0;
        foreach (var pose in lastAtTime.Values)
        {
            token.ThrowIfCancellationRequested();
            if (pose > 0) weights[key * targets + pose - 1] = 1;
            key++;
        }
        return new SceneMorphTrack(node, targets, lastAtTime.Keys, weights);
    }

    /// <summary>Retains the complete source pose domain, including duplicate times that share a playback key.</summary>
    private static string? Timing(AseGeometryObject obj) => obj.Frames.Count < 2 ? null : new JsonObject
    {
        ["aweAsePoseTiming"] = new JsonObject
        {
            ["version"] = 1,
            ["coincidentKeyPolicy"] = "last-authored-pose",
            ["sourcePoseTimes"] = new JsonArray(obj.Frames.Select(frame =>
                (JsonNode)JsonValue.Create((float)frame.TimeValue / AseParser.TicksPerSecond)).ToArray())
        }
    }.ToJsonString();

    /// <summary>Finds a donor by reference identity, never by a potentially repeated object label.</summary>
    private static int IndexOf(IReadOnlyList<AseGeometryObject> objects, AseGeometryObject selected)
    {
        for (var index = 0; index < objects.Count; index++) if (ReferenceEquals(objects[index], selected)) return index;
        throw new InvalidDataException("ASE donor selection escaped its original object domain.");
    }

    /// <summary>Bounds expanded corners, copied poses, animation weights and original metadata before allocation.</summary>
    private static void ValidateBudget(AseScene scene, AseScene? donor, CancellationToken token)
    {
        long bytes = 0;
        foreach (var frames in scene.Objects.Concat(donor?.Objects ?? []).Select(static obj => obj.Frames))
        {
            token.ThrowIfCancellationRequested();
            bytes = checked(bytes + 4096 + 4L * frames.Count * frames.Count);
            if (frames.Count > 0)
            {
                // Every pose expands over the rest topology, even when later source frames omit faces.
                // Reserve construction and immutable copies plus worst-case per-face material groups.
                var faces = (long)frames[0].Faces.Length;
                var corners = checked(3 * faces);
                bytes = checked(bytes + 128 * corners +
                    (48 * corners + 160 * faces) * (frames.Count - 1));
            }
            if (bytes > MaximumBytes) throw new NotSupportedException("ASE prepared object metadata exceeds the working budget.");
            foreach (var frame in frames)
            {
                token.ThrowIfCancellationRequested();
                bytes = checked(bytes + 48L * frame.Vertices.Length + 256L * frame.Faces.Length +
                    24L * frame.TexCoords.Length + 24L * frame.SourceTexCoords.Length + 24L * frame.TexFaces.Length +
                    24L * frame.CornerNormals.Length + 24L * frame.FaceNormals.Length + 8L * frame.CornerNormalVertexIndices.Length);
                if (bytes > MaximumBytes) throw new NotSupportedException("ASE prepared geometry exceeds the 512 MiB working budget.");
            }
        }
    }
}
